using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;
using NpgsqlTypes;

var builder=WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=128_000);
builder.Services.Configure<FormOptions>(o=>o.MultipartBodyLengthLimit=128_000);
var settings=builder.Configuration;
var origin=(settings["STOREFRONT_URL"]??"https://formative.info").TrimEnd('/');
if(!Uri.TryCreate(origin,UriKind.Absolute,out var storefront) || (storefront.Scheme!="https" && !(builder.Environment.IsDevelopment()&&storefront.Scheme=="http")) || storefront.AbsolutePath!="/" || !string.IsNullOrEmpty(storefront.Query)) throw new InvalidOperationException("Invalid STOREFRONT_URL.");
var allowed=(settings["ALLOWED_ORIGINS"]??origin).Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
builder.Services.AddCors(o=>o.AddPolicy("storefront",p=>p.WithOrigins(allowed).WithMethods("GET","POST").AllowAnyHeader()));
builder.Services.AddRateLimiter(o=>{o.RejectionStatusCode=429;o.AddPolicy("public",ctx=>RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString()??"unknown",_=>new FixedWindowRateLimiterOptions{PermitLimit=Math.Clamp(settings.GetValue("PUBLIC_RATE_LIMIT_PER_MINUTE",60),1,600),Window=TimeSpan.FromMinutes(1),QueueLimit=0}));o.OnRejected=async(ctx,ct)=>{ctx.HttpContext.Response.Headers["Retry-After"]="60";await ctx.HttpContext.Response.WriteAsJsonAsync(new{error="Too many requests. Please wait a minute."},ct);};});
builder.Services.AddSingleton(_=>NpgsqlDataSource.Create(DatabaseConfig.ConnectionString(settings)));
builder.Services.AddSingleton(_=>new Catalog(settings["CATALOG_PATH"]??Path.Combine(AppContext.BaseDirectory,"products.json")));
builder.Services.AddHttpClient("stripe",c=>{c.BaseAddress=new Uri("https://api.stripe.com/v1/");c.Timeout=TimeSpan.FromSeconds(18);});
var app=builder.Build();
app.UseCors("storefront");app.UseRateLimiter();
var db=app.Services.GetRequiredService<NpgsqlDataSource>();
if(args.Contains("--migrate-only")||settings.GetValue("RUN_MIGRATIONS_ON_START",true))
{
    await using var cmd=db.CreateCommand(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"schema.sql")));await cmd.ExecuteNonQueryAsync();
}
if(args.Contains("--migrate-only"))return;
// Parse catalog at startup; reject missing configuration early.
_ = app.Services.GetRequiredService<Catalog>();
var secret=settings["STRIPE_SECRET_KEY"]??"";var webhookSecret=settings["STRIPE_WEBHOOK_SECRET"]??"";var shipping=settings["STRIPE_SHIPPING_RATE_ID"]??"";
var checkoutEnabled=settings.GetValue<bool>("COMMERCE_ENABLED");
if(checkoutEnabled && (!Regex.IsMatch(secret,"^(sk|rk)_(test|live)_")||!webhookSecret.StartsWith("whsec_")||!shipping.StartsWith("shr_")))throw new InvalidOperationException("Configure Stripe credentials and shipping rate before enabling commerce.");
app.MapGet("/api/health",async (NpgsqlDataSource db,CancellationToken ct)=>{try{await using var c=db.CreateCommand("SELECT 1");await c.ExecuteScalarAsync(ct);return Results.Ok(new{status="healthy"});}catch{return Results.StatusCode(503);}});
app.MapPost("/api/contact",async (HttpRequest request,NpgsqlDataSource db,ILogger<Program> logger,CancellationToken ct)=>
{
    if(!request.HasFormContentType)return Results.BadRequest(new{error="Expected form data."});
    IFormCollection f;try{f=await request.ReadFormAsync(ct);}catch(InvalidDataException){return Results.BadRequest(new{error="Invalid form."});}
    if(f.Files.Count>0)return Results.BadRequest(new{error="Attachments are not accepted."});
    var name=f["name"].ToString().Trim();var method=f["preferredContact"].ToString().Trim();var email=f["email"].ToString().Trim();var phone=f["phone"].ToString().Trim();var message=f["message"].ToString().Trim();
    if(name.Length is <1 or >120 || message.Length is <1 or >5000 || method is not ("email" or "call" or "text" or "phone"))return Results.BadRequest(new{error="Check name, contact method and message."});
    if((method=="email"||email.Length>0)&&(email.Length is <3 or >254||!MailAddress.TryCreate(email,out var address)||address.Address!=email||!email.Contains('.')))return Results.BadRequest(new{error="Enter a valid email address."});
    if((method!="email"||phone.Length>0)&&(!Regex.IsMatch(phone,"^\\+?[0-9 .()\\-]{7,32}$")||phone.Count(char.IsDigit)<7))return Results.BadRequest(new{error="Enter a valid cell phone number."});
    try
    {
        var id=Guid.NewGuid();await using var cmd=db.CreateCommand("INSERT INTO contact_inquiries(id,name,preferred_contact,email,phone,message) VALUES($1,$2,$3,$4,$5,$6)");
        cmd.Parameters.AddWithValue(id);cmd.Parameters.AddWithValue(name);cmd.Parameters.AddWithValue(method);cmd.Parameters.AddWithValue(NpgsqlDbType.Text,(object?) (email.Length>0?email:null)??DBNull.Value);cmd.Parameters.AddWithValue(NpgsqlDbType.Text,(object?) (phone.Length>0?phone:null)??DBNull.Value);cmd.Parameters.AddWithValue(message);await cmd.ExecuteNonQueryAsync(ct);
        return Results.Json(new{received=true,reference=id},statusCode:201);
    }catch(Exception ex) when(ex is not OperationCanceledException){logger.LogError(ex,"Contact persistence failed");return Results.Json(new{error="Submission failed.",incidentRecorded=false},statusCode:500);}
}).RequireRateLimiting("public");
app.MapPost("/api/checkout",async (CheckoutInput input,Catalog catalog,NpgsqlDataSource db,IHttpClientFactory http,ILogger<Program> logger,CancellationToken ct)=>
{
    if(!checkoutEnabled)return Results.Json(new{error="Checkout is not yet enabled."},statusCode:503);
    Quote quote;try{quote=catalog.GetQuote(input);}catch(ArgumentException ex){return Results.BadRequest(new{error=ex.Message});}catch(Exception ex){logger.LogError(ex,"Catalog quote failed");return Results.Json(new{error="Product pricing is unavailable."},statusCode:503);}
    try
    {
        // Insert the server-priced immutable snapshot before creating a payment session.
        await using(var cmd=db.CreateCommand("INSERT INTO orders(id,cart_hash,items,subtotal_cents) VALUES($1,$2,$3,$4) ON CONFLICT(id) DO NOTHING"))
        {cmd.Parameters.AddWithValue(input.RequestId);cmd.Parameters.AddWithValue(quote.Hash);cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,JsonSerializer.Serialize(quote.Items,Catalog.JsonOptions));cmd.Parameters.AddWithValue(quote.Subtotal);await cmd.ExecuteNonQueryAsync(ct);}
        string? existingSession=null;string? existingUrl=null;
        await using(var cmd=db.CreateCommand("SELECT cart_hash,status,stripe_session_id,stripe_checkout_url FROM orders WHERE id=$1"))
        {cmd.Parameters.AddWithValue(input.RequestId);await using var reader=await cmd.ExecuteReaderAsync(ct);if(!await reader.ReadAsync(ct))return Results.StatusCode(500);if(reader.GetString(0)!=quote.Hash||reader.GetString(1)!="pending")return Results.Conflict(new{error="Checkout request expired or changed. Please try again."});existingSession=reader.IsDBNull(2)?null:reader.GetString(2);existingUrl=reader.IsDBNull(3)?null:reader.GetString(3);}
        var client=http.CreateClient("stripe");client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
        if(existingSession is not null)
        {
            using var check=await client.GetAsync("checkout/sessions/"+Uri.EscapeDataString(existingSession),ct);if(!check.IsSuccessStatusCode)return Results.Json(new{error="Unable to verify existing checkout."},statusCode:502);
            using var session=JsonDocument.Parse(await check.Content.ReadAsStringAsync(ct));if(session.RootElement.GetProperty("status").GetString()!="open"||existingUrl is null)return Results.Conflict(new{error="Checkout is already completed or expired. Check your order or retry."});return Results.Ok(new{url=existingUrl,sessionId=existingSession});
        }
        var fields=new Dictionary<string,string>{{"mode","payment"},{"payment_method_types[0]","card"},{"success_url",origin+"/checkout/success/?session_id={CHECKOUT_SESSION_ID}"},{"cancel_url",origin+"/cart/"},{"automatic_tax[enabled]","true"},{"billing_address_collection","required"},{"shipping_address_collection[allowed_countries][0]","US"},{"shipping_options[0][shipping_rate]",shipping},{"client_reference_id",input.RequestId.ToString()},{"metadata[formative_order_id]",input.RequestId.ToString()}};
        for(var i=0;i<quote.Items.Length;i++)
        {
            var line=quote.Items[i];var prefix=$"line_items[{i}]";fields[$"{prefix}[quantity]"]=line.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture);fields[$"{prefix}[price_data][currency]"]="usd";fields[$"{prefix}[price_data][unit_amount]"]=line.UnitCents.ToString(System.Globalization.CultureInfo.InvariantCulture);fields[$"{prefix}[price_data][tax_behavior]"]="exclusive";fields[$"{prefix}[price_data][product_data][name]"]=line.Name;fields[$"{prefix}[price_data][product_data][description]"]=string.Join(" · ",line.Labels);fields[$"{prefix}[price_data][product_data][tax_code]"]=line.TaxCode;
        }
        using var request=new HttpRequestMessage(HttpMethod.Post,"checkout/sessions"){Content=new FormUrlEncodedContent(fields)};request.Headers.TryAddWithoutValidation("Idempotency-Key",$"formative-{input.RequestId:N}");
        using var response=await client.SendAsync(request,ct);if(!response.IsSuccessStatusCode){logger.LogWarning("Stripe checkout creation returned {Status}",(int)response.StatusCode);return Results.Json(new{error="Checkout could not be started. Please try again."},statusCode:502);}
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));var sessionId=json.RootElement.GetProperty("id").GetString()??throw new InvalidDataException();var url=json.RootElement.GetProperty("url").GetString()??throw new InvalidDataException();if(!Uri.TryCreate(url,UriKind.Absolute,out var redirect)||redirect.Scheme!="https"||redirect.Host!="checkout.stripe.com")throw new InvalidDataException("Unexpected Stripe URL.");
        await using(var cmd=db.CreateCommand("UPDATE orders SET stripe_session_id=$2,stripe_checkout_url=$3,updated_at=now() WHERE id=$1 AND (stripe_session_id IS NULL OR stripe_session_id=$2)")){cmd.Parameters.AddWithValue(input.RequestId);cmd.Parameters.AddWithValue(sessionId);cmd.Parameters.AddWithValue(url);if(await cmd.ExecuteNonQueryAsync(ct)!=1)return Results.Conflict(new{error="Checkout session conflict."});}
        return Results.Ok(new{url,sessionId});
    }catch(Exception ex) when(ex is not OperationCanceledException){logger.LogError(ex,"Checkout failed for {OrderId}",input.RequestId);return Results.Json(new{error="Checkout is temporarily unavailable."},statusCode:503);}
}).RequireRateLimiting("public");
app.MapGet("/api/orders/session/{sessionId}",async (string sessionId,HttpResponse response,NpgsqlDataSource db,CancellationToken ct)=>
{
    response.Headers["Cache-Control"]="no-store";if(sessionId.Length>200||!Regex.IsMatch(sessionId,"^cs_(test|live)_[A-Za-z0-9_]+$"))return Results.NotFound();
    await using var cmd=db.CreateCommand("SELECT id,status FROM orders WHERE stripe_session_id=$1");cmd.Parameters.AddWithValue(sessionId);await using var r=await cmd.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return Results.NotFound();return Results.Ok(new{reference=r.GetGuid(0),status=r.GetString(1)});
}).RequireRateLimiting("public");
app.MapPost("/api/stripe/webhook",async (HttpRequest request,NpgsqlDataSource db,ILogger<Program> logger,CancellationToken ct)=>
{
    // Verify Stripe's signature against the unmodified request body, not a parsed/reserialized object.
    using var reader=new StreamReader(request.Body,new UTF8Encoding(false,true),detectEncodingFromByteOrderMarks:false);var payload=await reader.ReadToEndAsync(ct);
    if(!StripeSignature.Verify(payload,request.Headers["Stripe-Signature"].ToString(),webhookSecret,DateTimeOffset.UtcNow))return Results.BadRequest();
    try
    {
        using var doc=JsonDocument.Parse(payload);var root=doc.RootElement;var type=root.GetProperty("type").GetString();
        if(type is not ("checkout.session.completed" or "checkout.session.async_payment_succeeded" or "checkout.session.async_payment_failed" or "checkout.session.expired"))return Results.Ok();
        var ev=root.GetProperty("id").GetString()!;var obj=root.GetProperty("data").GetProperty("object");
        if(!obj.TryGetProperty("metadata",out var metadata)||!metadata.TryGetProperty("formative_order_id",out var orderId)||!Guid.TryParse(orderId.GetString(),out var id))return Results.Ok(); // Other Stripe integrations may share the account.
        var sid=obj.GetProperty("id").GetString()!;var payment=obj.GetProperty("payment_status").GetString();var subtotal=obj.GetProperty("amount_subtotal").GetInt64();var currency=obj.GetProperty("currency").GetString();
        var status=payment=="paid"&&(type is "checkout.session.completed" or "checkout.session.async_payment_succeeded")?"paid":type=="checkout.session.expired"?"expired":type=="checkout.session.async_payment_failed"?"failed":"pending";
        await using var con=await db.OpenConnectionAsync(ct);await using var tx=await con.BeginTransactionAsync(ct);
        await using(var cmd=new NpgsqlCommand("INSERT INTO stripe_events(id) VALUES($1) ON CONFLICT DO NOTHING",con,tx)){cmd.Parameters.AddWithValue(ev);if(await cmd.ExecuteNonQueryAsync(ct)==0){await tx.CommitAsync(ct);return Results.Ok();}}
        // The event must belong to this order and agree with the immutable server price.
        string? currentSession;long expected;string orderStatus;
        await using(var cmd=new NpgsqlCommand("SELECT stripe_session_id,subtotal_cents,status FROM orders WHERE id=$1 FOR UPDATE",con,tx)){cmd.Parameters.AddWithValue(id);await using var r=await cmd.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct)){return Results.StatusCode(503);}currentSession=r.IsDBNull(0)?null:r.GetString(0);expected=r.GetInt64(1);orderStatus=r.GetString(2);}
        if(currentSession!=sid||expected!=subtotal||currency!="usd"){logger.LogWarning("Stripe event did not match order {OrderId}",id);return Results.StatusCode(409);}
        if(orderStatus!="paid" && (status=="paid" || (orderStatus=="pending"&&status!="pending")))
        {
            var totals=obj.TryGetProperty("total_details",out var td)?td:default;
            long? Amount(JsonElement el,string name)=>el.ValueKind==JsonValueKind.Object&&el.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Number?value.GetInt64():null;
            string? JsonField(JsonElement el,string name)=>el.ValueKind==JsonValueKind.Object&&el.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Object?value.GetRawText():null;
            var delivery=JsonField(obj,"shipping_details");if(delivery is null&&obj.TryGetProperty("collected_information",out var collected))delivery=JsonField(collected,"shipping_details");
            await using var cmd=new NpgsqlCommand("UPDATE orders SET status=$2,updated_at=now(),total_cents=$3,tax_cents=$4,shipping_cents=$5,customer_details=$6,shipping_details=$7,paid_at=CASE WHEN $2='paid' THEN now() ELSE paid_at END WHERE id=$1",con,tx);
            cmd.Parameters.AddWithValue(id);cmd.Parameters.AddWithValue(status);cmd.Parameters.AddWithValue(NpgsqlDbType.Bigint,(object?)Amount(obj,"amount_total")??DBNull.Value);cmd.Parameters.AddWithValue(NpgsqlDbType.Bigint,(object?)Amount(totals,"amount_tax")??DBNull.Value);cmd.Parameters.AddWithValue(NpgsqlDbType.Bigint,(object?)Amount(totals,"amount_shipping")??DBNull.Value);cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,(object?)JsonField(obj,"customer_details")??DBNull.Value);cmd.Parameters.AddWithValue(NpgsqlDbType.Jsonb,(object?)delivery??DBNull.Value);await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);return Results.Ok();
    }catch(Exception ex) when(ex is not OperationCanceledException){logger.LogError(ex,"Stripe webhook processing failed");return Results.StatusCode(500);}
});
app.Run();
public partial class Program { }

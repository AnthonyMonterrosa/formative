using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;

public sealed record OptionValue(string Id, string Label, int PriceDeltaCents);
public sealed record ProductOption(string Id, string Label, OptionValue[] Values);
public sealed record Product(string Id, string Name, int BasePriceCents, bool Published, string? TaxCode, ProductOption[] Options);
public sealed record CartItem(string ProductId, Dictionary<string,string> Selection, int Quantity);
public sealed record CheckoutInput(Guid RequestId, CartItem[] Items);
public sealed record QuotedItem(string ProductId, string Name, Dictionary<string,string> Selection, string[] Labels, int Quantity, int UnitCents, string TaxCode);
public sealed record Quote(QuotedItem[] Items, long Subtotal, string Hash);
public sealed class Catalog
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    readonly Dictionary<string,Product> _products;
    public Catalog(string path) => _products=(JsonSerializer.Deserialize<Product[]>(File.ReadAllText(path),JsonOptions) ?? throw new InvalidDataException("Missing catalog.")).ToDictionary(p=>p.Id,StringComparer.Ordinal);
    public Quote GetQuote(CheckoutInput input)
    {
        if(input.RequestId==Guid.Empty || input.Items is null || input.Items.Length is <1 or >20) throw new ArgumentException("Invalid checkout request.");
        var lines=new List<QuotedItem>(); var keys=new HashSet<string>(StringComparer.Ordinal); long total=0;
        foreach(var item in input.Items)
        {
            if(item is null || item.ProductId is null || !_products.TryGetValue(item.ProductId,out var p) || !p.Published) throw new ArgumentException("One or more products are not available for sale.");
            if(item.Quantity is <1 or >99 || item.Selection is null || item.Selection.Count!=p.Options.Length) throw new ArgumentException("Invalid quantity or product configuration.");
            if(p.TaxCode is null || !Regex.IsMatch(p.TaxCode,"^txcd_[0-9]+$")) throw new InvalidOperationException("Product tax code is not configured.");
            var chosen=new Dictionary<string,string>(StringComparer.Ordinal); var labels=new List<string>(); int cents=p.BasePriceCents;
            foreach(var group in p.Options.OrderBy(g=>g.Id,StringComparer.Ordinal))
            {
                if(!item.Selection.TryGetValue(group.Id,out var id)) throw new ArgumentException("Missing product option.");
                var value=group.Values.FirstOrDefault(v=>v.Id==id) ?? throw new ArgumentException("Unknown product option.");
                chosen[group.Id]=value.Id; labels.Add($"{group.Label}: {value.Label}"); cents=checked(cents+value.PriceDeltaCents);
            }
            if(cents is <1 or >99999999) throw new InvalidOperationException("Invalid catalog price.");
            var key=p.Id+":"+JsonSerializer.Serialize(chosen,JsonOptions); if(!keys.Add(key)) throw new ArgumentException("Duplicate configuration; combine quantities.");
            total=checked(total+(long)cents*item.Quantity); lines.Add(new(p.Id,p.Name,chosen,labels.ToArray(),item.Quantity,cents,p.TaxCode));
        }
        if(total>99999999) throw new ArgumentException("Order exceeds maximum checkout value.");
        var normalized=lines.OrderBy(l=>l.ProductId,StringComparer.Ordinal).ThenBy(l=>JsonSerializer.Serialize(l.Selection,JsonOptions),StringComparer.Ordinal).ToArray();
        return new(normalized,total,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(normalized,JsonOptions)))));
    }
}
public static class StripeSignature
{
    public static bool Verify(string payload,string header,string secret,DateTimeOffset now)
    {
        if(string.IsNullOrWhiteSpace(secret)||string.IsNullOrWhiteSpace(header)) return false;
        var parts=header.Split(',').Select(x=>x.Trim().Split('=',2)).Where(x=>x.Length==2).ToArray();
        var ts=parts.FirstOrDefault(x=>x[0]=="t")?[1];
        if(!long.TryParse(ts,NumberStyles.None,CultureInfo.InvariantCulture,out var timestamp)||Math.Abs((decimal)now.ToUnixTimeSeconds()-timestamp)>300) return false;
        var expected=HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),Encoding.UTF8.GetBytes(ts+"."+payload));
        foreach(var candidate in parts.Where(x=>x[0]=="v1"))
        {
            try {var actual=Convert.FromHexString(candidate[1]);if(CryptographicOperations.FixedTimeEquals(actual,expected))return true;} catch(FormatException){}
        }
        return false;
    }
}
public static class DatabaseConfig
{
    public static string ConnectionString(IConfiguration configuration)
    {
        var raw=configuration["DATABASE_URL"] ?? throw new InvalidOperationException("DATABASE_URL is required.");
        if(!raw.StartsWith("postgres://",StringComparison.OrdinalIgnoreCase)&&!raw.StartsWith("postgresql://",StringComparison.OrdinalIgnoreCase)) return raw;
        var uri=new Uri(raw);var user=uri.UserInfo.Split(':',2);if(user.Length!=2)throw new InvalidOperationException("Invalid database URL.");
        var cs=new NpgsqlConnectionStringBuilder {Host=uri.Host,Port=uri.IsDefaultPort?5432:uri.Port,Database=Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),Username=Uri.UnescapeDataString(user[0]),Password=Uri.UnescapeDataString(user[1]),SslMode=SslMode.Require};
        // Render internal connections support TLS; explicitly opt out only for local Compose.
        if(configuration.GetValue<bool>("LOCAL_DATABASE_NO_TLS"))cs.SslMode=SslMode.Disable;
        return cs.ConnectionString;
    }
}

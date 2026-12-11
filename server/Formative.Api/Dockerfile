FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY server/Formative.Api/Formative.Api.csproj ./
RUN dotnet restore
COPY server/Formative.Api/ ./
RUN dotnet publish -c Release -o /out --no-restore /p:UseAppHost=false
COPY public/data/products.json /out/products.json
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_URLS=http://+:8080 ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet","Formative.Api.dll"]

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ShopLedger.slnx ./
COPY src/ShopLedger.Domain/ShopLedger.Domain.csproj src/ShopLedger.Domain/
COPY src/ShopLedger.Infrastructure/ShopLedger.Infrastructure.csproj src/ShopLedger.Infrastructure/
COPY src/ShopLedger.Api/ShopLedger.Api.csproj src/ShopLedger.Api/
RUN dotnet restore src/ShopLedger.Api/ShopLedger.Api.csproj
COPY src/ src/
RUN dotnet publish src/ShopLedger.Api/ShopLedger.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ShopLedger.Api.dll"]

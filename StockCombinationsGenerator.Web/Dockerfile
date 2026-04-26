FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["NuGet.Config", "./"]
COPY ["StockCombinationsGenerator/StockCombinationsGenerator.csproj", "StockCombinationsGenerator/"]
COPY ["StockCombinationsGenerator.Web/StockCombinationsGenerator.Web.csproj", "StockCombinationsGenerator.Web/"]

RUN dotnet restore "StockCombinationsGenerator.Web/StockCombinationsGenerator.Web.csproj" --configfile ./NuGet.Config

COPY . .
RUN dotnet publish "StockCombinationsGenerator.Web/StockCombinationsGenerator.Web.csproj" -c Release -o /app/publish

FROM nginx:1.27-alpine AS final
WORKDIR /usr/share/nginx/html

COPY StockCombinationsGenerator.Web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/publish/wwwroot .

EXPOSE 80

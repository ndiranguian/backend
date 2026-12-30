# Build:  docker build -t drinkapp-api backend/DrinkApp.Api     (or use "gcloud run deploy --source", see README)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY DrinkApp.Api.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Cloud Run sends traffic to port 8080. The website itself is served by Firebase Hosting, not by this container.
ENV ASPNETCORE_URLS=http://+:8080 \
    Hosting__BehindProxy=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "DrinkApp.Api.dll"]

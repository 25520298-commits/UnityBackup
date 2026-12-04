FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["GameBackend.csproj", "./"]
RUN dotnet restore "GameBackend.csproj"

COPY . .
RUN dotnet publish "GameBackend.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:5259
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 5259
COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "GameBackend.dll"]

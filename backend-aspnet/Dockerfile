# ASP.NET Core backend (Django had no Dockerfile — it used nixpacks/Procfile).
# This is provided as a convenience for side-by-side runs and deployment.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ChatRoom.Api/ChatRoom.Api.csproj src/ChatRoom.Api/
RUN dotnet restore src/ChatRoom.Api/ChatRoom.Api.csproj
COPY src/ src/
RUN dotnet publish src/ChatRoom.Api/ChatRoom.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ChatRoom.Api.dll"]
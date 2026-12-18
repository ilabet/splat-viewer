# Social Splat Mobile - the viewer gateway, packaged for Railway (or any container host).
#
# The gateway never sees a Second Life password: the phone logs in to Linden Lab directly. This
# service only hands out a login token, records who is online, and proxies textures so the phone
# does not have to fetch full-size images over a mobile connection.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY api/Server.csproj api/
RUN dotnet restore api/Server.csproj

COPY api/ api/
RUN dotnet publish api/Server.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends astcenc \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./

# Railway sets PORT; the app must listen on it and on every interface.
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

# A health check the platform can hit to know the service is alive.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD dotnet --info > /dev/null || exit 1

ENTRYPOINT ["dotnet", "Server.dll"]

# ---------- Stage 1: build (heavy .NET SDK, thrown away afterwards) ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only the project file first and restore packages. Docker caches this layer,
# so later builds are fast unless the package list changes.
COPY Api.csproj ./
RUN dotnet restore

# Now copy the rest of the source and publish a release build.
COPY . .
RUN dotnet publish Api.csproj -c Release -o /app --no-restore

# ---------- Stage 2: run (small ASP.NET runtime, this is what we ship) ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app ./

# Listen on 8080 inside the container, and do not run as root.
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Api.dll"]

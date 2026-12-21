# Learn about building .NET container images:
# https://github.com/dotnet/dotnet-docker/blob/main/samples/README.md
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /source

# Copy project files and restore as distinct layers
COPY --link global.json Directory.Build.props Directory.Packages.props ./
COPY --link src/ServiceScheduler.Domain/*.csproj src/ServiceScheduler.Domain/
COPY --link src/ServiceScheduler.Api/*.csproj src/ServiceScheduler.Api/
RUN dotnet restore -a $TARGETARCH src/ServiceScheduler.Api/ServiceScheduler.Api.csproj

# Copy source code and publish app
COPY --link src/ src/
RUN dotnet publish -a $TARGETARCH --no-restore -o /app src/ServiceScheduler.Api/ServiceScheduler.Api.csproj


# Runtime stage: non-chiseled so tzdata is present for IANA zones (DESIGN.md §11)
FROM mcr.microsoft.com/dotnet/aspnet:10.0
EXPOSE 8080
WORKDIR /app
COPY --link --from=build /app .
USER $APP_UID
ENTRYPOINT ["./ServiceScheduler.Api"]

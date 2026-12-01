# Build stage image
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
WORKDIR "/src"
# Obligation calculation tests start MongoDB through Testcontainers. A docker
# build has no Docker daemon, so those tests cannot run here. The pull request
# workflow runs the full suite with dotnet test, where Docker is available.
RUN dotnet build WasteBatteriesObligationsBe.slnx -c Debug \
 && dotnet tests/WasteBatteriesObligationsBe.Tests.Unit/bin/Debug/net10.0/WasteBatteriesObligationsBe.Tests.Unit.dll \
 && dotnet tests/WasteBatteriesObligationsBe.Tests.Integration/bin/Debug/net10.0/WasteBatteriesObligationsBe.Tests.Integration.dll \
      -namespace- WasteBatteriesObligationsBe.Tests.Integration.ObligationCalculation
RUN dotnet publish src/WasteBatteriesObligationsBe -c Release -o /app/publish /p:UseAppHost=false

# Final production image
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

USER root
# curl is a CDP platform healthcheck requirement.
# archive.ubuntu.com (HTTP) times out from the CI runners, so apt cannot see
# the curl package. The Azure Ubuntu mirror serves the same suites over HTTPS.
RUN set -eux; \
    sed -i \
      -e 's|http://archive.ubuntu.com/ubuntu/|https://azure.archive.ubuntu.com/ubuntu/|g' \
      -e 's|http://security.ubuntu.com/ubuntu/|https://azure.archive.ubuntu.com/ubuntu/|g' \
      /etc/apt/sources.list.d/ubuntu.sources \
 && apt-get update -o Acquire::Retries=5 \
 && apt-get install -y --no-install-recommends curl \
 && apt-get clean \
 && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8085
ENTRYPOINT ["dotnet", "WasteBatteriesObligationsBe.dll"]

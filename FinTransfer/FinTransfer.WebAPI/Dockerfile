FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER root
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

COPY ["FinTransfer.WebAPI/FinTransfer.WebAPI.csproj", "FinTransfer.WebAPI/"]
COPY ["FinTransfer.Infrastructure/FinTransfer.Infrastructure.csproj", "FinTransfer.Infrastructure/"]
COPY ["FinTransfer.Application/FinTransfer.Application.csproj", "FinTransfer.Application/"]
COPY ["FinTransfer.Domain/FinTransfer.Domain.csproj", "FinTransfer.Domain/"]
COPY ["FinTransfer.Core/FinTransfer.Core.csproj", "FinTransfer.Core/"]

RUN dotnet restore "FinTransfer.WebAPI/FinTransfer.WebAPI.csproj"

COPY . .
WORKDIR "/src/FinTransfer.WebAPI"
RUN dotnet build "FinTransfer.WebAPI.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "FinTransfer.WebAPI.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "FinTransfer.WebAPI.dll"]
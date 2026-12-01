FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["FinTransfer.sln", "./"]
COPY ["FinTransfer.Core/FinTransfer.Core.csproj", "FinTransfer.Core/"]
COPY ["FinTransfer.Domain/FinTransfer.Domain.csproj", "FinTransfer.Domain/"]
COPY ["FinTransfer.Application/FinTransfer.Application.csproj", "FinTransfer.Application/"]
COPY ["FinTransfer.Infrastructure/FinTransfer.Infrastructure.csproj", "FinTransfer.Infrastructure/"]
COPY ["FinTransfer.Hangfire/FinTransfer.Hangfire.csproj", "FinTransfer.Hangfire/"]

RUN dotnet restore "FinTransfer.Hangfire/FinTransfer.Hangfire.csproj"

COPY . .
WORKDIR "/src/FinTransfer.Hangfire"
RUN dotnet publish "FinTransfer.Hangfire.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8081
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "FinTransfer.Hangfire.dll"]
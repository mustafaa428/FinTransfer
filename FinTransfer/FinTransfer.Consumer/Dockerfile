FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["FinTransfer.sln", "./"]
COPY ["FinTransfer.Core/FinTransfer.Core.csproj", "FinTransfer.Core/"]
COPY ["FinTransfer.Domain/FinTransfer.Domain.csproj", "FinTransfer.Domain/"]
COPY ["FinTransfer.Application/FinTransfer.Application.csproj", "FinTransfer.Application/"]
COPY ["FinTransfer.Infrastructure/FinTransfer.Infrastructure.csproj", "FinTransfer.Infrastructure/"]
COPY ["FinTransfer.Consumer/FinTransfer.Consumer.csproj", "FinTransfer.Consumer/"]

RUN dotnet restore "FinTransfer.Consumer/FinTransfer.Consumer.csproj"

COPY . .
WORKDIR "/src/FinTransfer.Consumer"
RUN dotnet publish "FinTransfer.Consumer.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "FinTransfer.Consumer.dll"]
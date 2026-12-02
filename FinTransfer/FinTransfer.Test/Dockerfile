FROM mcr.microsoft.com/dotnet/sdk:10.0 AS test
WORKDIR /src

# Proje dosyalarını kopyala ve bağımlılıkları restore et
COPY ["FinTransfer.Test/FinTransfer.Test.csproj", "FinTransfer.Test/"]
COPY ["FinTransfer.WebAPI/FinTransfer.WebAPI.csproj", "FinTransfer.WebAPI/"]
COPY ["FinTransfer.Application/FinTransfer.Application.csproj", "FinTransfer.Application/"]
COPY ["FinTransfer.Infrastructure/FinTransfer.Infrastructure.csproj", "FinTransfer.Infrastructure/"]
COPY ["FinTransfer.Domain/FinTransfer.Domain.csproj", "FinTransfer.Domain/"]
COPY ["FinTransfer.Core/FinTransfer.Core.csproj", "FinTransfer.Core/"]

RUN dotnet restore "FinTransfer.Test/FinTransfer.Test.csproj"

# Tüm kaynak kodları kopyala
COPY . .

WORKDIR /src/FinTransfer.Test
ENTRYPOINT ["dotnet", "test", "FinTransfer.Test.csproj", "--configuration", "Release", "--no-restore", "--logger:console;verbosity=normal"]
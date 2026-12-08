# Lunora Dayline automated checks

Run the Core regression checks:

```powershell
dotnet build .\tests\Lunora.Dayline.Tests\Lunora.Dayline.Tests.csproj --no-restore
dotnet run --project .\tests\Lunora.Dayline.Tests\Lunora.Dayline.Tests.csproj --no-build
```

Run isolated HTTP API integration checks (starts a temporary API process on a free loopback port and uses a disposable data directory):

```powershell
.\tests\Api.Integration.Tests.ps1
```

The API integration script restores its environment variables, stops its temporary process, and deletes its temporary data directory on completion. It does not access the user's real Atlas data.
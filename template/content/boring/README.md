# Starter

Placeholder README (the full version arrives with the setup scripts). It will cover prerequisites, Azure bootstrap and deploying.

## Run locally

```
aspire run
```

The AppHost starts SQL Server, applies migrations (`migrations`), then the API and the Worker.
Scalar is at `/scalar/` on the API.

Every API endpoint needs a token. Locally the API trusts `dotnet user-jwts` tokens; give users scopes through `scp`
and services app roles through `roles` (role = permission + `.All`), as Entra does:

```
dotnet user-jwts create --project src/Hosts/Starter.Api --audience starter-api --claim "scp=Orders.Read Orders.Write Orders.Audit.Read"
dotnet user-jwts create --project src/Hosts/Starter.Api --audience starter-api --claim "roles=Orders.Read.All"
```

## Tests

```
dotnet test
```

Integration tests start a SQL Server container through Aspire, so they need Docker (or another OCI runtime).

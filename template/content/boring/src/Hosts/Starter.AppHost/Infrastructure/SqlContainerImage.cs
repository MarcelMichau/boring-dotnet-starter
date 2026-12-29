namespace Starter.AppHost.Infrastructure;

internal static class SqlContainerImage
{
    public const string Registry = "mcr.microsoft.com";
    public const string Image = "mssql/azure-sql-db-server";
    public const string Sha256 = "a3591ad6a6b0e47e768de141cd211c0bef2bf0b739cec0ff21b777894d6b411a";

    public static IResourceBuilder<SqlServerServerResource> WithAzureSqlDatabaseImage(this IResourceBuilder<SqlServerServerResource> builder) =>
        builder
            .WithImageRegistry(Registry)
            .WithImage(Image)
            .WithImageSHA256(Sha256);
}

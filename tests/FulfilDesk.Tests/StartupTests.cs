using System.Diagnostics;
using FulfilDesk.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FulfilDesk.Tests;

public sealed class StartupTests
{
    [Theory]
    [InlineData("unsafe-listener", "Only http/https")]
    [InlineData("absent-schema", "schema absent/outdated")]
    [InlineData("outdated-schema", "schema absent/outdated")]
    [InlineData("different-source", "source URL does not match")]
    [InlineData("kestrel-override", "Kestrel endpoints/HTTP_PORTS")]
    [InlineData("content-root-override", "Web content root must be")]
    [InlineData("forwarded-override", "Automatic forwarded-header trust")]
    [InlineData("render-operational", "Only PortfolioDemo mode")]
    [InlineData("demo-operational-config", "Demo mode rejects operational configuration")]
    [InlineData("demo-content-root", "Demo content root must be")]
    [InlineData("demo-migrate", "Demo maintenance is disabled")]
    [InlineData("demo-check", "Demo maintenance is disabled")]
    public async Task Normal_startup_fails_closed_without_migrating_or_listening(string kind, string expected)
    {
        await using var factory = new DeskFactory();
        using var schemaDirectory = new DeskTestDirectory();
        var relative = kind is "absent-schema" or "outdated-schema" ? schemaDirectory.RelativePath : factory.RelativeData;
        if (kind == "outdated-schema")
        {
            using var empty = new DeskDb(new DbContextOptionsBuilder<DeskDb>().UseSqlite($"Data Source={Path.Combine(schemaDirectory.PathOnDisk, "fulfildesk.db")};Pooling=False").Options);
            await empty.Database.OpenConnectionAsync();
        }
        var start = AppProcess(relative, kind == "different-source" ? "http://127.0.0.1:8081" : "http://127.0.0.1:8080");
        if (kind is "content-root-override" or "demo-content-root") start.WorkingDirectory = Path.Combine(start.WorkingDirectory, "wwwroot");
        start.Environment["ASPNETCORE_URLS"] = kind == "unsafe-listener" ? "http://0.0.0.0:5090" : "http://127.0.0.1:5090";
        if (kind == "kestrel-override") start.Environment["Kestrel__Endpoints__Unsafe__Url"] = "http://0.0.0.0:5091";
        if (kind == "forwarded-override") start.Environment["ASPNETCORE_FORWARDEDHEADERS_ENABLED"] = "true";
        if (kind == "render-operational") start.Environment["RENDER"] = "true";
        if (kind.StartsWith("demo-", StringComparison.Ordinal))
        {
            start.Environment["FulfilDesk__Mode"] = "PortfolioDemo";
            if (kind != "demo-operational-config")
            {
                start.Environment.Remove("FulfilDesk__DataDirectory");
                start.Environment.Remove("FulfilDesk__NexaCartBaseUrl");
            }
            if (kind is "demo-migrate" or "demo-check") start.ArgumentList.Add(kind["demo-".Length..]);
        }
        var ownedDatabase = Path.Combine(factory.DataPath, "fulfildesk.db");
        var before = await File.ReadAllBytesAsync(ownedDatabase);
        var (exitCode, output) = await Run(start);
        Assert.NotEqual(0, exitCode);
        Assert.Contains(expected, output);
        Assert.Equal(before, await File.ReadAllBytesAsync(ownedDatabase));
        Assert.Empty(factory.HttpDouble.Requests);
    }

    [Theory]
    [InlineData("mismatch", "different NexaCart URL")]
    [InlineData("missing-row", "Cannot establish")]
    [InlineData("missing-table", "Cannot establish")]
    public async Task Explicit_migration_rejects_unowned_databases_before_changing_SQLite(string kind, string expected)
    {
        await using var factory = new DeskFactory();
        await using (var db = factory.NewDb())
        {
            db.Activities.Add(new() { AtUtc = DateTime.UtcNow, Action = "Fictional entry", Detail = "Data must survive rejection." });
            await db.SaveChangesAsync();
            // An existing fixture with a pending migration will expose any schema writes before validation.
            await db.Database.ExecuteSqlRawAsync("DELETE FROM __EFMigrationsHistory");
            if (kind == "missing-row") await db.Database.ExecuteSqlRawAsync("DELETE FROM Metadata");
            if (kind == "missing-table") await db.Database.ExecuteSqlRawAsync("DROP TABLE Metadata");
        }
        var database = Path.Combine(factory.DataPath, "fulfildesk.db");
        var before = await File.ReadAllBytesAsync(database);
        var start = AppProcess(factory.RelativeData, "http://127.0.0.1:8081");
        start.ArgumentList.Add("migrate");

        var (exitCode, output) = await Run(start);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(expected, output);
        Assert.Equal(before, await File.ReadAllBytesAsync(database));
        // SQLite can create a WAL index even for a read-only connection. It must not append any changes.
        if (File.Exists(database + "-wal")) Assert.Equal(0, new FileInfo(database + "-wal").Length);
    }

    [Fact]
    public async Task Explicit_migration_initializes_fresh_storage_and_reopens_the_same_canonical_source()
    {
        using var owned = new DeskTestDirectory();
        var start = AppProcess(owned.RelativePath, "http://127.0.0.1:8080");
        start.ArgumentList.Add("migrate");
        var (created, createOutput) = await Run(start);
        Assert.True(created == 0, createOutput);
        var database = Path.Combine(owned.PathOnDisk, "fulfildesk.db");
        await using var db = new DeskDb(new DbContextOptionsBuilder<DeskDb>().UseSqlite($"Data Source={database};Pooling=False").Options);
        Assert.Equal("http://127.0.0.1:8080/", await db.Metadata.Select(x => x.SourceUrl).SingleAsync());
        db.Activities.Add(new() { AtUtc = DateTime.UtcNow, Action = "Fictional entry", Detail = "Data must survive migration." });
        await db.SaveChangesAsync();
        start.Environment["FulfilDesk__NexaCartBaseUrl"] = "http://127.0.0.1:8080/";
        var (reopened, reopenOutput) = await Run(start);
        Assert.True(reopened == 0, reopenOutput);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal("Fictional entry", await db.Activities.Select(x => x.Action).SingleAsync());
    }

    [Fact]
    public async Task Migration_ownership_preflight_reads_the_committed_marker_from_the_WAL()
    {
        await using var factory = new DeskFactory();
        await using var writer = factory.NewDb();
        await writer.Database.OpenConnectionAsync();
        var metadata = await writer.Metadata.SingleAsync();
        metadata.SourceUrl = "http://127.0.0.1:8081/";
        await writer.SaveChangesAsync();
        var database = Path.Combine(factory.DataPath, "fulfildesk.db");
        var main = await File.ReadAllBytesAsync(database);
        var wal = await File.ReadAllBytesAsync(database + "-wal");
        Assert.NotEmpty(wal);
        var start = AppProcess(factory.RelativeData, "http://127.0.0.1:8080");
        start.ArgumentList.Add("migrate");

        var (exitCode, output) = await Run(start);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("different NexaCart URL", output);
        Assert.Equal(main, await File.ReadAllBytesAsync(database));
        Assert.Equal(wal, await File.ReadAllBytesAsync(database + "-wal"));
    }

    [Fact]
    public async Task Diagnostic_check_requires_current_schema_and_migration_preserves_legacy_attempts()
    {
        using var data = new DeskTestDirectory();
        const string source = "http://127.0.0.1:8080/";
        var database = Path.Combine(data.PathOnDisk, "fulfildesk.db");
        var check = AppProcess(data.RelativePath, source);
        check.ArgumentList.Add("check");
        var (absent, absentOutput) = await Run(check);
        Assert.NotEqual(0, absent);
        Assert.Contains("database absent", absentOutput);
        Assert.False(File.Exists(database));

        await using var db = new DeskDb(new DbContextOptionsBuilder<DeskDb>().UseSqlite($"Data Source={database};Pooling=False").Options);
        await db.GetService<IMigrator>().MigrateAsync("20261113142013_InitialDesk");
        db.Metadata.Add(new() { SourceUrl = source });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO RefreshAttempts (AtUtc, Success, Message) VALUES ('2026-11-13 12:00:00', 1, 'Historical attempt')");
        var (old, oldOutput) = await Run(check);
        Assert.NotEqual(0, old);
        Assert.Contains("schema outdated", oldOutput);
        Assert.Single(await db.Database.GetPendingMigrationsAsync());

        var migrate = AppProcess(data.RelativePath, source);
        migrate.ArgumentList.Add("migrate");
        var (migrated, migrateOutput) = await Run(migrate);
        Assert.True(migrated == 0, migrateOutput);
        var legacy = await db.RefreshAttempts.AsNoTracking().SingleAsync();
        Assert.Equal("Historical attempt", legacy.Message);
        Assert.Null(legacy.OrdersChecked);
        Assert.Null(legacy.DurationMs);
        var (ready, readyOutput) = await Run(check);
        Assert.True(ready == 0, readyOutput);
        Assert.Contains("FulfilDesk operational check: OK", readyOutput);
        Assert.Contains(source, readyOutput);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    private static ProcessStartInfo AppProcess(string relativeData, string source)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            WorkingDirectory = Path.Combine(DeskFactory.Root, "src/FulfilDesk.Web") };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["FulfilDesk__Mode"] = "Operational";
        start.Environment["FulfilDesk__DataDirectory"] = relativeData;
        start.Environment["FulfilDesk__NexaCartBaseUrl"] = source;
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:5090";
        return start;
    }

    private static async Task<(int ExitCode, string Output)> Run(ProcessStartInfo start)
    {
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, await output + await error);
    }
}

namespace PostgresDeployer.Cli.Tests.Integration;

using System.Diagnostics;
using PostgresDeployer.Cli.Commands;
using PostgresDeployer.Core.Tests.Integration;

public class OnlyFilterIntegrationTests
{
    private static async Task<(int ExitCode, string Output)> RunAsync(TestDatabase db,
        string schema, string seeds, string only, bool dryRun)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var arg in new[] { typeof(DeployCommand).Assembly.Location, "deploy",
                     "--connection-string", db.ConnectionString, "--schema", schema,
                     "--init-data", seeds, "--extensions", "pgcrypto", "--only", only,
                     dryRun ? "--dry-run" : "--yes" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }

    [PostgresFact]
    public async Task Deploy_OnlySeeds_DryRunAndExecutionExcludeSchemaGroups()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        await db.ExecuteAsync("CREATE TABLE \"SeedLog\" (\"Id\" INT);");
        schema.Write("NewTable.sql", "CREATE TABLE \"Unexpected\" (\"Id\" INT);");
        schema.Write("v.sql", "CREATE OR REPLACE VIEW \"UnexpectedView\" AS SELECT 1 AS \"Id\";");
        seeds.Write("seed.sql", "INSERT INTO \"SeedLog\" VALUES (42);");

        var preview = await RunAsync(db, schema.Path, seeds.Path, "seeds", true);
        Assert.Equal(0, preview.ExitCode);
        Assert.Contains("[Init Data]", preview.Output);
        Assert.DoesNotContain("[New Tables]", preview.Output);
        Assert.DoesNotContain("[Views]", preview.Output);
        Assert.DoesNotContain("[Extensions]", preview.Output);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM \"SeedLog\""));

        var result = await RunAsync(db, schema.Path, seeds.Path, "seeds", false);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM \"SeedLog\" WHERE \"Id\" = 42"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname IN ('Unexpected', 'UnexpectedView')"));
    }

    [PostgresFact]
    public async Task Deploy_OtherScopes_ExecuteOnlySelectedGroupsAndRejectUnknownValue()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        schema.Write("table.sql", "CREATE TABLE \"ScopedTable\" (\"Id\" INT);");
        schema.Write("view.sql", "CREATE OR REPLACE VIEW \"ScopedView\" AS SELECT 1 AS \"Id\";");
        schema.Write("function.sql", "CREATE OR REPLACE FUNCTION scoped_fn() RETURNS INT LANGUAGE SQL AS 'SELECT 1';");
        schema.Write("sequence.sql", "CREATE SEQUENCE IF NOT EXISTS scoped_seq;");
        schema.Write("procedure.sql", "CREATE OR REPLACE PROCEDURE scoped_proc() LANGUAGE SQL AS 'SELECT 1';");
        seeds.Write("seed.sql", "INSERT INTO \"ScopedTable\" VALUES (42);");

        var invalid = await RunAsync(db, schema.Path, seeds.Path, "typo", false);
        Assert.Equal(1, invalid.ExitCode);
        Assert.Contains("Invalid --only", invalid.Output);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'ScopedTable'"));

        var views = await RunAsync(db, schema.Path, seeds.Path, "VIEWS", false);
        Assert.Equal(0, views.ExitCode);
        Assert.Contains("[Views]", views.Output);
        Assert.DoesNotContain("[New Tables]", views.Output);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_views WHERE viewname = 'ScopedView'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'ScopedTable'"));

        var tables = await RunAsync(db, schema.Path, seeds.Path, "tables", false);
        Assert.Equal(0, tables.ExitCode);
        Assert.Contains("[New Tables]", tables.Output);
        Assert.DoesNotContain("[Views]", tables.Output);
        Assert.DoesNotContain("[Init Data]", tables.Output);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM \"ScopedTable\""));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_extension WHERE extname = 'pgcrypto'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'scoped_seq'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_proc WHERE proname IN ('scoped_fn', 'scoped_proc')"));

        var all = await RunAsync(db, schema.Path, seeds.Path, "all", false);
        Assert.Equal(0, all.ExitCode);
        foreach (var name in new[] { "Extensions", "Sequences", "Functions", "Procedures", "Views", "Init Data" })
            Assert.Contains($"[{name}]", all.Output);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM \"ScopedTable\" WHERE \"Id\" = 42"));
    }

    [PostgresFact]
    public async Task Deploy_OnlyViews_RetainsCascadeBlocker_ButOnlySeedsIgnoresUnselectedBlocker()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE VIEW "ScopedView" AS SELECT 1 AS "OldName";
            CREATE VIEW "ExternalView" AS SELECT "OldName" FROM "ScopedView";
            """);
        schema.Write("view.sql", "CREATE OR REPLACE VIEW \"ScopedView\" AS SELECT 1 AS \"NewName\";");
        seeds.Write("seed.sql", "SELECT 42;");

        var views = await RunAsync(db, schema.Path, seeds.Path, "views", true);
        Assert.Equal(1, views.ExitCode);
        Assert.Contains("[BLOCKED]", views.Output);
        Assert.Contains("[Drop Views (Pre-Alter)]", views.Output);
        var seedOnly = await RunAsync(db, schema.Path, seeds.Path, "seeds", true);
        Assert.Equal(0, seedOnly.ExitCode);
        Assert.DoesNotContain("[BLOCKED]", seedOnly.Output);
        Assert.DoesNotContain("[Drop Views (Pre-Alter)]", seedOnly.Output);
        Assert.Contains("[Init Data]", seedOnly.Output);
    }
}

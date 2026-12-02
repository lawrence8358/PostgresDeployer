namespace PostgresDeployer.Core.Tests.Integration;

using Microsoft.Extensions.Logging.Abstractions;
using PostgresDeployer.Core.Models;
using PostgresDeployer.Core.Services;

public class AtomicDeploymentIntegrationTests
{
    [PostgresFact]
    public async Task FailedSeed_RollsBackEarlierTablesColumnsChecksAndData()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "Supplier" ("Kind" INT, CONSTRAINT "CK_Kind" CHECK ("Kind" IN (0,1,2,3)));
            INSERT INTO "Supplier" VALUES (0);
            """);
        schema.Write("Supplier.sql", """
            CREATE TABLE "Supplier" ("Kind" INT, "Added" TEXT,
                CONSTRAINT "CK_Kind" CHECK ("Kind" IN (0,1,2,3,4)));
            """);
        schema.Write("New.sql", "CREATE TABLE \"New\" (\"Id\" INT);");
        seeds.Write("01.sql", "INSERT INTO \"Supplier\" (\"Kind\") VALUES (4);");
        seeds.Write("02.sql", "INSERT INTO \"Supplier\" (\"Kind\") VALUES (99);");
        var settings = db.CreateSettings(schema.Path);
        settings.Paths.InitData = seeds.Path;
        settings.Options.ExecuteSeedData = true;
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);

        var results = await orchestrator.ExecuteAsync(settings, await orchestrator.AnalyzeAsync(settings));

        Assert.Contains(results, r => !r.Success && r.ErrorMessage!.Contains("23514"));
        Assert.All(results, r => { Assert.True(r.RolledBack); Assert.False(r.Success); Assert.Equal(0, r.StatementsExecuted); });
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'New'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.columns WHERE table_name = 'Supplier' AND column_name = 'Added'
            """));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM \"Supplier\""));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ExecuteAsync("INSERT INTO \"Supplier\" VALUES (4);"));
    }

    [PostgresFact]
    public async Task ContinueOnError_CollectsLaterFailures_ButRollsBackEveryGroupIncludingExtensions()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        var settings = db.CreateSettings(schema.Path);
        settings.Options.StopOnError = false;
        var plan = new DeployPlan { Groups =
        [
            new() { Name = "Extensions", Statements = ["CREATE EXTENSION pgcrypto; CREATE EXTENSION postgis;"] },
            new() { Name = "Tables", Statements = ["CREATE TABLE \"T\" (\"Id\" INT);"] },
            new() { Name = "Failure1", Statements = ["SELECT 1/0;"] },
            new() { Name = "Data", Statements = ["INSERT INTO \"T\" VALUES (1);"] },
            new() { Name = "Failure2", Statements = ["SELECT 2/0;"] }
        ] };
        var results = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance).ExecuteAsync(settings, plan);
        Assert.Equal(5, results.Count);
        Assert.Contains(results, r => r.GroupName == "Failure1" && r.ErrorMessage!.Contains("22012"));
        Assert.Contains(results, r => r.GroupName == "Failure2" && r.ErrorMessage!.Contains("22012"));
        Assert.All(results, r => Assert.True(r.RolledBack));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'T'"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_extension WHERE extname IN ('pgcrypto', 'postgis')"));
    }

    [PostgresFact]
    public async Task IncompatibleConcurrentIndex_RollsBackEarlierGroups()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        var plan = new DeployPlan { Groups =
        [
            new() { Name = "Tables", Statements = ["CREATE TABLE \"T\" (\"Id\" INT);"] },
            new() { Name = "Index", Statements = ["CREATE INDEX CONCURRENTLY \"IX_T\" ON \"T\" (\"Id\");"] }
        ] };
        var results = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
            .ExecuteAsync(db.CreateSettings(schema.Path), plan);
        Assert.Contains(results, r => r.ErrorMessage!.Contains("25001"));
        Assert.All(results, r => Assert.True(r.RolledBack));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'T'"));
    }

    [PostgresFact]
    public async Task ExplicitCommitInLaterScript_IsRejectedBeforeAnyGroupRuns()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        var plan = new DeployPlan { Groups =
        [
            new() { Name = "Tables", Statements = ["CREATE TABLE \"T\" (\"Id\" INT);"] },
            new() { Name = "Seeds", Statements = ["INSERT INTO \"T\" VALUES (1); /* x */ COMMIT;"] }
        ] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
            .ExecuteAsync(db.CreateSettings(schema.Path), plan));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'T'"));
    }

    [PostgresFact]
    public async Task CancellationAfterEarlierGroup_RollsBackItsChanges()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var cts = new CancellationTokenSource();
        var plan = new DeployPlan { Groups =
        [
            new() { Name = "Tables", Statements = ["CREATE TABLE \"T\" (\"Id\" INT);"] },
            new() { Name = "CancelHere", Statements = ["INSERT INTO \"T\" VALUES (1);"] }
        ] };
        var results = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
            .ExecuteAsync(db.CreateSettings(schema.Path), plan,
                new InlineProgress(message => { if (message.Contains("CancelHere")) cts.Cancel(); }), cts.Token);
        Assert.All(results, r => { Assert.False(r.Success); Assert.True(r.RolledBack); });
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relname = 'T'"));
    }

    private sealed class InlineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

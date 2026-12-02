namespace PostgresDeployer.Core.Tests.Integration;

using Microsoft.Extensions.Logging.Abstractions;
using PostgresDeployer.Core.Models;
using PostgresDeployer.Core.Services;

public class ConstraintIndexIntegrationTests
{
    private const string TableSql = """
        CREATE TABLE "Usage" (
            "Id" INT NOT NULL,
            "TargetId" INT NOT NULL,
            CONSTRAINT "PK_Usage" PRIMARY KEY ("Id"),
            CONSTRAINT "AK_Usage_Target_Id" UNIQUE ("TargetId", "Id"),
            CONSTRAINT "EX_Usage_Target" EXCLUDE USING btree ("TargetId" WITH =)
        );
        CREATE INDEX "IX_Usage_Target" ON "Usage" ("TargetId");
        """;

    [PostgresFact]
    public async Task AnalyzeAndExecute_UnchangedConstraints_DoNotDropBackingIndexes()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var dir = new TempSchemaDirectory();
        await db.ExecuteAsync(TableSql);
        dir.Write("Usage.sql", TableSql);
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        var settings = db.CreateSettings(dir.Path);

        var plan = await orchestrator.AnalyzeAsync(settings);

        Assert.DoesNotContain(plan.Groups.SelectMany(g => g.Changes),
            c => c.Type is ChangeType.DropIndex or ChangeType.RecreateIndex or ChangeType.CreateIndex);
        Assert.All(await orchestrator.ExecuteAsync(settings, plan), r => Assert.True(r.Success, r.ErrorMessage));
        Assert.Equal(3L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_constraint WHERE conrelid = 'public.\"Usage\"'::regclass AND contype IN ('p', 'u', 'x')"));
    }

    [PostgresFact]
    public async Task Analyze_UniqueIndexSourceMatchingConstraint_DoesNotCreateDuplicate()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var dir = new TempSchemaDirectory();
        await db.ExecuteAsync(TableSql);
        dir.Write("Usage.sql", TableSql.Replace(
            "CONSTRAINT \"AK_Usage_Target_Id\" UNIQUE (\"TargetId\", \"Id\"),", "") +
            "CREATE UNIQUE INDEX \"AK_Usage_Target_Id\" ON \"Usage\" (\"TargetId\", \"Id\");");

        var plan = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
            .AnalyzeAsync(db.CreateSettings(dir.Path));

        Assert.DoesNotContain(plan.Groups.SelectMany(g => g.Changes),
            c => c.ColumnName == "AK_Usage_Target_Id");
    }

    [PostgresFact]
    public async Task Analyze_RemovedStandaloneIndexReferencedByForeignKey_StillDropsIndex()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var dir = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "Parent" ("Id" INT NOT NULL);
            CREATE UNIQUE INDEX "UX_Parent" ON "Parent" ("Id");
            CREATE TABLE "Child" ("ParentId" INT REFERENCES "Parent" ("Id"));
            """);
        dir.Write("Parent.sql", "CREATE TABLE \"Parent\" (\"Id\" INT NOT NULL);");

        var plan = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
            .AnalyzeAsync(db.CreateSettings(dir.Path));

        Assert.Contains(plan.Groups.SelectMany(g => g.Changes),
            c => c.Type == ChangeType.DropIndex && c.ColumnName == "UX_Parent");
    }

    [PostgresFact]
    public async Task Analyze_UniqueIndexSourceConflictingWithConstraint_RejectsIndependentRebuild()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var dir = new TempSchemaDirectory();
        await db.ExecuteAsync(TableSql);
        dir.Write("Usage.sql", TableSql.Replace(
            "CONSTRAINT \"AK_Usage_Target_Id\" UNIQUE (\"TargetId\", \"Id\"),", "") +
            "CREATE UNIQUE INDEX \"AK_Usage_Target_Id\" ON \"Usage\" (\"Id\", \"TargetId\");");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance)
                .AnalyzeAsync(db.CreateSettings(dir.Path)));

        Assert.Contains("AK_Usage_Target_Id", error.Message);
        Assert.Equal(3L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_constraint WHERE conrelid = 'public.\"Usage\"'::regclass AND contype IN ('p', 'u', 'x')"));
    }
}

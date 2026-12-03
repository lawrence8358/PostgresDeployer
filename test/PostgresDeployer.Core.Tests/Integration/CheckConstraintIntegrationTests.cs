namespace PostgresDeployer.Core.Tests.Integration;

using Microsoft.Extensions.Logging.Abstractions;
using PostgresDeployer.Core.Services;
using PostgresDeployer.Core.Models;

public class CheckConstraintIntegrationTests
{
    [PostgresFact]
    public async Task NotValidCheck_IsStillDetectedAsChanged()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "T" ("Value" INTEGER);
            ALTER TABLE "T" ADD CONSTRAINT "CK_Value" CHECK ("Value" > 0) NOT VALID;
            """);
        schema.Write("T.sql", "CREATE TABLE \"T\" (\"Value\" INTEGER, CONSTRAINT \"CK_Value\" CHECK (\"Value\" > 0));");
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        var settings = db.CreateSettings(schema.Path);
        var plan = await orchestrator.AnalyzeAsync(settings);
        Assert.Equal(ChangeType.RecreateCheckConstraint, Assert.Single(plan.Groups.SelectMany(g => g.Changes)).Type);
        Assert.All(await orchestrator.ExecuteAsync(settings, plan), r => Assert.True(r.Success, r.ErrorMessage));
        Assert.False((await orchestrator.AnalyzeAsync(settings)).HasChanges);
    }

    [PostgresTheory]
    [InlineData("VARCHAR(50)", "\"Value\" IN ('Package', 'Supplier')", "((\"Value\")::text = ANY (ARRAY[('Package'::character varying)::text, ('Supplier'::varchar(50))::text]))")]
    [InlineData("TEXT", "\"Value\" IN ('Package', 'Supplier')", "((\"Value\")::text = ANY (ARRAY[('Package'::character varying)::text, ('Supplier'::varchar(50))::text]))")]
    [InlineData("INTEGER", "\"Value\" IN (1, 2, 3)", "(((\"Value\")::integer) = ANY (ARRAY[(1::integer), ((2)), (3::integer)]))")]
    [InlineData("VARCHAR(50)", "\"Value\" IN ('O''Brien', 'x,y', '::text (fake)')", "\"Value\" = ANY (ARRAY['O''Brien'::varchar(50)::text, 'x,y'::varchar::text, '::text (fake)'::text])")]
    [InlineData("TEXT", "\"Value\" IN ('Pac', 'Supplier')", "\"Value\" = ANY (ARRAY['Package'::varchar(3)::text, 'Supplier'::varchar::text])")]
    public async Task EquivalentInAndAny_AreUnchangedInBothDirections(string type, string inExpression, string anyExpression)
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        foreach (var (actual, desired) in new[] { (inExpression, anyExpression), (anyExpression, inExpression) })
        {
            await db.ExecuteAsync($"CREATE TABLE \"T\" (\"Value\" {type}, CONSTRAINT \"CK_Value\" CHECK ({actual}));");
            schema.Write("T.sql", $"CREATE TABLE \"T\" (\"Value\" {type}, CONSTRAINT \"CK_Value\" CHECK ({desired}));");
            var plan = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance).AnalyzeAsync(db.CreateSettings(schema.Path));
            Assert.False(plan.HasChanges, $"{type}: {actual} -> {desired}");
            Assert.Empty(plan.Cautions);
            Assert.Empty(plan.Blockers);
            await db.ExecuteAsync("DROP TABLE \"T\";");
        }
    }

    [PostgresTheory]
    [InlineData("VARCHAR(50)", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" IN ('Package', 'Supplier', 'New')")]
    [InlineData("TEXT", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" IN ('Package')")]
    [InlineData("INTEGER", "\"Value\" IN (1, 2)", "\"Value\" = ANY (ARRAY[1,2,3])")]
    [InlineData("INTEGER", "\"Value\" IN (1, 2, 3)", "\"Value\" = ANY (ARRAY[1,2])")]
    [InlineData("VARCHAR(50)", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" <> ANY (ARRAY['Package'::varchar::text, 'Supplier'::text])")]
    [InlineData("INTEGER", "\"Value\" IN (1, 2)", "\"Value\" <> ANY (ARRAY[1,2])")]
    [InlineData("TEXT", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" = ANY (ARRAY['package'::text, 'Supplier'::text])")]
    [InlineData("TEXT", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" = ANY (ARRAY['Package'::varchar(3)::text, 'Supplier'::text])")]
    [InlineData("VARCHAR(50)", "\"Value\" IN ('Pac', 'Sup')", "\"Value\"::varchar(3)::text IN ('Pac', 'Sup')")]
    [InlineData("TEXT", "\"Value\" IN ('Package', 'Supplier')", "\"Value\" IN ('Package', 'Supplier')", true)]
    public async Task RealCheckChanges_AreRebuiltAndBecomeIdempotent(string type, string actual, string desired, bool noInherit = false)
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync($"CREATE TABLE \"T\" (\"Value\" {type}, CONSTRAINT \"CK_Value\" CHECK ({actual}));");
        var definition = $"CHECK ({desired})" + (noInherit ? " NO INHERIT" : "");
        schema.Write("T.sql", $"CREATE TABLE \"T\" (\"Value\" {type}, CONSTRAINT \"CK_Value\" {definition});");
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        var settings = db.CreateSettings(schema.Path);
        var plan = await orchestrator.AnalyzeAsync(settings);
        Assert.Equal(ChangeType.RecreateCheckConstraint, Assert.Single(plan.Groups.SelectMany(g => g.Changes)).Type);
        Assert.All(await orchestrator.ExecuteAsync(settings, plan), r => Assert.True(r.Success, r.ErrorMessage));
        Assert.False((await orchestrator.AnalyzeAsync(settings)).HasChanges);
    }

    [PostgresFact]
    public async Task VarcharInAndExplicitCastAny_DoNotRebuildOnRepeatedAnalysis()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "T" ("DataType" VARCHAR(50), CONSTRAINT "CK_DataType" CHECK (
                (("DataType")::text = ANY (ARRAY[('Package'::character varying)::text,
                    ('VersionLicenseRule'::character varying)::text, ('Supplier'::character varying)::text,
                    ('LicenseTerm'::character varying)::text, ('InternalPackageRules'::character varying)::text]))));
            """);
        schema.Write("T.sql", """
            CREATE TABLE "T" ("DataType" VARCHAR(50), CONSTRAINT "CK_DataType"
                CHECK ("DataType" IN ('Package', 'VersionLicenseRule', 'Supplier', 'LicenseTerm', 'InternalPackageRules')));
            """);
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        for (var i = 0; i < 2; i++)
        {
            var plan = await orchestrator.AnalyzeAsync(db.CreateSettings(schema.Path));
            Assert.False(plan.HasChanges, string.Join("; ", plan.Groups.SelectMany(g => g.Changes).Select(c => c.Description)));
            Assert.Empty(plan.Cautions);
            Assert.Empty(plan.Blockers);
        }
    }

    [PostgresFact]
    public async Task ChangedCheck_IsPlannedBeforeSeeds_AndAllowsNewKind()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "Supplier" ("Kind" INT,
                CONSTRAINT "CK_Supplier_Kind" CHECK ("Kind" IS NULL OR "Kind" IN (0,1,2,3)));
            """);
        schema.Write("Supplier.sql", """
            CREATE TABLE "Supplier" ("Kind" INT,
                CONSTRAINT "CK_Supplier_Kind" CHECK ("Kind" IS NULL OR "Kind" IN (0,1,2,3,4)));
            """);
        seeds.Write("seed.sql", "INSERT INTO \"Supplier\" VALUES (4);");
        var settings = db.CreateSettings(schema.Path);
        settings.Paths.InitData = seeds.Path;
        settings.Options.ExecuteSeedData = true;
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);

        var plan = await orchestrator.AnalyzeAsync(settings);

        Assert.Contains(plan.Groups.SelectMany(g => g.Statements),
            sql => sql.Contains("DROP CONSTRAINT \"CK_Supplier_Kind\""));
        Assert.Empty(plan.Cautions);
        Assert.Empty(plan.Blockers);
        var results = await orchestrator.ExecuteAsync(settings, plan);
        Assert.All(results, r => Assert.True(r.Success, r.ErrorMessage));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM \"Supplier\" WHERE \"Kind\" = 4"));
        var second = await orchestrator.AnalyzeAsync(settings);
        Assert.DoesNotContain(second.Groups.SelectMany(g => g.Statements), sql => sql.Contains("CK_Supplier_Kind"));
    }

    [PostgresFact]
    public async Task AddedRemovedAndColumnChecks_AreOrderedAndIdempotent()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "T" ("Old" INT, "Kind" INT,
                CONSTRAINT "CK_Remove" CHECK ("Kind" > -1),
                CONSTRAINT "CK_Change" CHECK ("Old" > 0));
            """);
        schema.Write("T.sql", """
            CREATE TABLE "T" ("Added" INT, "Kind" INT,
                CONSTRAINT "CK_Add" CHECK ("Kind" IN (0, 1, 2)),
                CONSTRAINT "CK_Change" CHECK ("Added" > 0));
            """);
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        var settings = db.CreateSettings(schema.Path);
        var plan = await orchestrator.AnalyzeAsync(settings);
        Assert.Contains(plan.Groups.SelectMany(g => g.Changes), c => c.Type == ChangeType.CreateCheckConstraint);
        Assert.Contains(plan.Groups.SelectMany(g => g.Changes), c => c.Type == ChangeType.DropCheckConstraint);
        var results = await orchestrator.ExecuteAsync(settings, plan);
        Assert.All(results, r => Assert.True(r.Success, r.ErrorMessage));
        await db.ExecuteAsync("INSERT INTO \"T\" VALUES (1, 2);");
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ExecuteAsync("INSERT INTO \"T\" VALUES (-1, 2);"));
        Assert.False((await orchestrator.AnalyzeAsync(settings)).HasChanges);
    }

    [PostgresFact]
    public async Task EquivalentChecks_WithInlineUnnamedStringsCastsAndComments_HaveNoChanges()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        const string sql = """
            CREATE TABLE "T" (
                "Kind" INT CHECK ("Kind" IS NOT NULL AND "Kind" IN (0,1,2)),
                "Text" VARCHAR(30),
                CONSTRAINT "CK_Text" CHECK (
                    "Text" IN ('CHECK (fake)', 'UPPER', 'O''Brien', 'x,y')),
                /* CHECK (not_a_column > 0) */
                CONSTRAINT "CK_Multi" CHECK ("Kind" > 0 OR "Text" = 'MixedCase') NO INHERIT
            );
            """;
        await db.ExecuteAsync(sql);
        schema.Write("T.sql", sql);
        var orchestrator = new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance);
        var plan = await orchestrator.AnalyzeAsync(db.CreateSettings(schema.Path));
        Assert.False(plan.HasChanges, string.Join("; ", plan.Groups.SelectMany(g => g.Changes).Select(c => c.Description)));
    }

    [PostgresFact]
    public async Task CheckStringLiteralCaseChanges_AreNotNormalizedAway()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "T" ("Text" TEXT, CONSTRAINT "CK_Text" CHECK ("Text" IN ('UPPER', 'a')));
            """);
        schema.Write("T.sql", """
            CREATE TABLE "T" ("Text" TEXT, CONSTRAINT "CK_Text" CHECK ("Text" IN ('upper', 'a')));
            """);
        var plan = await new DeployOrchestrator(NullLogger<DeployOrchestrator>.Instance).AnalyzeAsync(db.CreateSettings(schema.Path));
        Assert.Equal(ChangeType.RecreateCheckConstraint, Assert.Single(plan.Groups.SelectMany(g => g.Changes)).Type);
    }
}


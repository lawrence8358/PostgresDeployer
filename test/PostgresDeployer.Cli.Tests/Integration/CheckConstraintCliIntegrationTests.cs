namespace PostgresDeployer.Cli.Tests.Integration;

using System.Diagnostics;
using PostgresDeployer.Cli.Commands;
using PostgresDeployer.Core.Tests.Integration;

public class CheckConstraintCliIntegrationTests
{
    [PostgresFact]
    public async Task DiffAndDryRun_EquivalentVarcharCheck_HaveNoTableChanges()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "T" ("Value" VARCHAR(50), CONSTRAINT "CK_Value" CHECK (
                "Value"::text = ANY (ARRAY['Package'::varchar::text, 'Supplier'::varchar(50)::text])));
            """);
        schema.Write("T.sql", """
            CREATE TABLE "T" ("Value" VARCHAR(50), CONSTRAINT "CK_Value" CHECK ("Value" IN ('Package', 'Supplier')));
            """);
        foreach (var command in new[] { "diff", "deploy" })
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { typeof(DeployCommand).Assembly.Location, command,
                         "--connection-string", db.ConnectionString, "--schema", schema.Path })
                start.ArgumentList.Add(arg);
            if (command == "deploy") start.ArgumentList.Add("--dry-run");
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var output = await stdout + await stderr;
            Assert.Equal(0, process.ExitCode);
            Assert.DoesNotContain("CK_Value", output);
            Assert.DoesNotContain("[~CHECK]", output);
            Assert.DoesNotContain("DROP CONSTRAINT", output);
            Assert.Contains("0 caution(s)", output);
            Assert.DoesNotContain("[BLOCKED]", output);
        }
    }

    [PostgresFact]
    public async Task DiffAndDryRun_ShowChangedCheck_WithoutApplyingIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        using var schema = new TempSchemaDirectory();
        using var seeds = new TempSchemaDirectory();
        await db.ExecuteAsync("""
            CREATE TABLE "Supplier" ("Kind" INT, CONSTRAINT "CK_Supplier_Kind" CHECK ("Kind" IN (0,1,2,3)));
            """);
        schema.Write("Supplier.sql", """
            CREATE TABLE "Supplier" ("Kind" INT, CONSTRAINT "CK_Supplier_Kind" CHECK ("Kind" IN (0,1,2,3,4)));
            """);
        seeds.Write("seed.sql", "INSERT INTO \"Supplier\" VALUES (4);");

        foreach (var command in new[] { "diff", "deploy" })
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { typeof(DeployCommand).Assembly.Location, command,
                         "--connection-string", db.ConnectionString, "--schema", schema.Path, "--init-data", seeds.Path })
                start.ArgumentList.Add(arg);
            if (command == "deploy") start.ArgumentList.Add("--dry-run");
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var output = await stdout + await stderr;
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("CK_Supplier_Kind", output);
            Assert.True(output.IndexOf("[Table Changes]", StringComparison.Ordinal) < output.IndexOf("[Init Data]", StringComparison.Ordinal));
            Assert.Contains(command == "diff" ? "DROP CONSTRAINT" : "[~CHECK]", output);
            Assert.Contains("0 caution(s)", output);
            Assert.DoesNotContain("[BLOCKED]", output);
            Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM \"Supplier\""));
            await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ExecuteAsync("INSERT INTO \"Supplier\" VALUES (4);"));
        }
    }
}

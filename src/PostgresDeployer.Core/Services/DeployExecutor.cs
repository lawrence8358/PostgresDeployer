namespace PostgresDeployer.Core.Services;

using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Npgsql;
using PostgresDeployer.Core.Helpers;
using PostgresDeployer.Core.Interfaces;
using PostgresDeployer.Core.Models;
using PostgresDeployer.Core.Resources;

/// <summary>
/// SQL 交易執行引擎。
/// 完整部署共用單一交易；任一群組失敗則全部 ROLLBACK。
/// 成功則 COMMIT，失敗則 ROLLBACK。
/// </summary>
public class DeployExecutor : IDeployExecutor
{
    private readonly string _connectionString;
    private readonly ILogger<DeployExecutor> _logger;

    public DeployExecutor(string connectionString, ILogger<DeployExecutor> logger)
    {
        _connectionString = connectionString;
        _logger = logger;
    }

    public async Task<DeployResult> ExecuteGroupAsync(
        DeployGroup group,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (group.Statements.Count == 0)
            return new DeployResult { Success = true, GroupName = group.Name };
        var results = await ExecutePlanAsync(new DeployPlan { Groups = [group] }, true, progress, ct);
        var result = results[0];
        result.GroupName = group.Name;
        if (results.Count > 1)
            result.ErrorMessage = string.Join(Environment.NewLine, results.Select(r => r.ErrorMessage).Where(m => m != null));
        return result;
    }

    public async Task<List<DeployResult>> ExecutePlanAsync(
        DeployPlan plan, bool stopOnError = true, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!plan.HasChanges) return [];
        // 腳本自行 COMMIT 會破壞部署的原子性，必須在執行任何群組前拒絕。
        foreach (var statement in plan.Groups.SelectMany(g => g.Statements).SelectMany(SqlTextScanner.SplitStatements))
        {
            var mask = SqlTextScanner.Mask(statement.Text).TrimStart();
            if (Regex.IsMatch(mask, @"^(?:BEGIN|COMMIT|END|ROLLBACK|ABORT|SAVEPOINT|RELEASE|START\s+TRANSACTION|PREPARE\s+TRANSACTION)\b",
                    RegexOptions.IgnoreCase))
                throw new InvalidOperationException(CoreStrings.Get("Deploy_TransactionControl"));
        }

        var results = new List<DeployResult>();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            var total = plan.Groups.Count(g => g.Statements.Count > 0);
            var index = 0;
            foreach (var group in plan.Groups)
            {
                if (group.Statements.Count == 0) continue;
                ct.ThrowIfCancellationRequested();
                progress?.Report(CoreStrings.Format("Deploy_Progress", ++index, total, group.Name));
                await tx.SaveAsync("pgd_group", ct);
                var result = await ExecuteGroupInTransactionAsync(group, conn, tx, progress, ct);
                results.Add(result);
                if (!result.Success)
                {
                    if (stopOnError || ct.IsCancellationRequested) break;
                    await tx.RollbackAsync("pgd_group", ct);
                }
                await tx.ReleaseAsync("pgd_group", ct);
            }
            if (results.Any(r => !r.Success))
            {
                await tx.RollbackAsync(CancellationToken.None);
                MarkRolledBack();
            }
            else
                await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            results.Add(new DeployResult
            {
                GroupName = "Deployment", Success = false,
                ErrorMessage = ex is OperationCanceledException ? CoreStrings.Get("Deploy_Cancelled") : ex.Message
            });
            MarkRolledBack();
        }
        return results;

        void MarkRolledBack()
        {
            foreach (var result in results)
            {
                result.RolledBack = true;
                if (result.Success) result.ErrorMessage = CoreStrings.Get("Deploy_RolledBack");
                result.Success = false;
                result.StatementsExecuted = 0;
            }
            _logger.LogWarning("{Message}", CoreStrings.Get("Deploy_RolledBack"));
            progress?.Report(CoreStrings.Get("Deploy_RolledBack"));
        }
    }

    private async Task<DeployResult> ExecuteGroupInTransactionAsync(
        DeployGroup group, NpgsqlConnection conn, NpgsqlTransaction tx,
        IProgress<string>? progress, CancellationToken ct)
    {
        if (group.Statements.Count == 0)
        {
            return new DeployResult
            {
                Success = true,
                GroupName = group.Name,
                StatementsExecuted = 0,
                Duration = TimeSpan.Zero
            };
        }

        var sw = Stopwatch.StartNew();
        int executed = 0;

        try
        {
            foreach (var sql in group.Statements)
            {
                ct.ThrowIfCancellationRequested();

                var logSql = sql.Length > 120 ? sql[..120] + "..." : sql;
                _logger.LogInformation("[SQL] {Sql}", logSql);

                progress?.Report(CoreStrings.Format("Deploy_Executing", group.Name, executed + 1, group.Statements.Count));

                await using var cmd = new NpgsqlCommand(sql, conn, tx);
                cmd.CommandTimeout = 120;
                await cmd.ExecuteNonQueryAsync(ct);

                executed++;
            }

            sw.Stop();

            _logger.LogInformation("[PENDING COMMIT] {Group}: {Count} statement(s) executed ({Duration:F1}s)",
                group.Name, executed, sw.Elapsed.TotalSeconds);

            return new DeployResult
            {
                Success = true,
                GroupName = group.Name,
                StatementsExecuted = executed,
                Duration = sw.Elapsed
            };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            _logger.LogWarning("[CANCEL] {Group}: deployment cancelled by user", group.Name);

            return new DeployResult
            {
                Success = false,
                GroupName = group.Name,
                ErrorMessage = CoreStrings.Get("Deploy_Cancelled"),
                Duration = sw.Elapsed
            };
        }
        catch (Exception ex)
        {
            sw.Stop();

            // 偷湋是否為 extension 導致的類別/函數不存在錯誤，給予更清楚的提示
            var errorMessage = ex.Message;
            if (ex is NpgsqlException npEx)
            {
                var sqlState = npEx.SqlState;
                // 42704 = undefined_object，只有「型別不存在」才可能是缺 extension（constraint／index 不存在與 extension 無關）
                // 42883 = undefined_function
                if ((sqlState == "42704" && ex.Message.Contains("type \"", StringComparison.Ordinal))
                    || sqlState == "42883")
                {
                    errorMessage = ex.Message + "\n" + CoreStrings.Get("Deploy_ExtensionHint");
                }
            }

            var failedSql = executed < group.Statements.Count ? group.Statements[executed] : null;

            // 附上失敗的來源檔案（與行號），否則整份表檔失敗時只看得到 syntax error，難以定位
            var location = DescribeFailureLocation(group, executed, failedSql, ex);
            if (location != null)
                errorMessage = errorMessage + "\n" + location;

            _logger.LogError("[ERROR] {Group}: {Message}", group.Name, errorMessage);

            return new DeployResult
            {
                Success = false,
                GroupName = group.Name,
                ErrorMessage = errorMessage,
                FailedSql = failedSql,
                Duration = sw.Elapsed
            };
        }
    }

    /// <summary>
    /// 產生「失敗位置」說明：來源標籤（通常為檔名），若能由 PostgreSQL 錯誤位置換算則附上行號。
    /// </summary>
    private static string? DescribeFailureLocation(DeployGroup group, int statementIndex, string? failedSql, Exception ex)
    {
        if (statementIndex >= group.StatementLabels.Count)
            return null;

        var label = group.StatementLabels[statementIndex];
        var line = failedSql != null ? TryGetErrorLine(failedSql, ex) : null;

        return line.HasValue
            ? CoreStrings.Format("Deploy_FailedAtLine", label, line.Value)
            : CoreStrings.Format("Deploy_FailedAt", label);
    }

    private static readonly Regex SyntaxErrorTokenPattern = new(
        @"at or near ""(?<token>(?:[^""]|"""")*)""", RegexOptions.Compiled);

    /// <summary>
    /// 將語法錯誤（42601）的錯誤位置換算為原始 SQL 的行號。
    /// 多陳述式的 command 會被 Npgsql 拆成多段送出，Position 是相對於失敗那一段的 1-based 字元位置，
    /// 而 Npgsql 不公開是哪一段；因此逐段套用 Position，只在「near "X"」的 token 恰好對上唯一一段時才回傳行號，
    /// 無法確定時回傳 null（只顯示檔名，不給錯誤的行號）。
    /// </summary>
    private static int? TryGetErrorLine(string sql, Exception ex)
    {
        if (ex is not PostgresException { SqlState: "42601" } pgEx || pgEx.Position <= 0)
            return null;

        var tokenMatch = SyntaxErrorTokenPattern.Match(pgEx.MessageText);
        if (!tokenMatch.Success || tokenMatch.Groups["token"].Length == 0)
            return null;
        var token = tokenMatch.Groups["token"].Value.Replace("\"\"", "\"");

        int? found = null;
        foreach (var stmt in SqlTextScanner.SplitStatements(sql))
        {
            var offset = stmt.Start + pgEx.Position - 1;
            if (offset >= stmt.Start + stmt.Text.Length)
                continue;
            if (string.CompareOrdinal(sql, offset, token, 0, token.Length) != 0)
                continue;
            // token 必須完整對上（"CREAT" 不可匹配 "CREATE"）
            var after = offset + token.Length;
            if (after < sql.Length && IsWordChar(token[^1]) && IsWordChar(sql[after]))
                continue;
            if (found.HasValue)
                return null; // 多段都對得上，無法確定
            found = offset;
        }

        return found.HasValue ? SqlTextScanner.GetLineNumber(sql, found.Value) : null;

        static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
}

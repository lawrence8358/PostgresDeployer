namespace PostgresDeployer.Core.Models;

/// <summary>CHECK 約束；Definition 保留可執行 SQL，CanonicalDefinition 由 PostgreSQL 產生。</summary>
public class CheckConstraintDefinition
{
    public string ConstraintName { get; set; } = "";
    public string Definition { get; set; } = "";
    public string? CanonicalDefinition { get; set; }
}

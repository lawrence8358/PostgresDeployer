namespace PostgresDeployer.Core.Models;

/// <summary>本次計畫包含的群組範圍；限定範圍不會自動加入其他群組的相依物件。</summary>
public enum DeploymentScope
{
    All,
    Tables,
    Views,
    Seeds
}

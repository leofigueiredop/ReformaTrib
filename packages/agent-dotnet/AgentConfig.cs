namespace Rnv.McpAgent;

public class AgentConfig
{
    public string BrainUrl { get; set; } = "";
    public string BrainToken { get; set; } = "";
    public string TenantId { get; set; } = "";
    public string DbType { get; set; } = "hana";
    public string HanaHost { get; set; } = "";
    public int HanaPort { get; set; } = 30013;
    public string HanaUser { get; set; } = "";
    public string HanaPassword { get; set; } = "";
    public string HanaSchema { get; set; } = "";
}

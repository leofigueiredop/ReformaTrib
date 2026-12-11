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

    // SAP Service Layer (opcional). Preenchido, o brain chama a API do ERP através deste agent —
    // útil quando o acesso direto ao banco não tem credencial. Vazio desliga o relay.
    public string SlBaseUrl { get; set; } = "";
    public string SlCompanyDb { get; set; } = "";
    public string SlUserName { get; set; } = "";
    public string SlPassword { get; set; } = "";
    // URL absoluta só é aceita se o host estiver aqui (ou for o host de SlBaseUrl). Vazio = apenas SlBaseUrl.
    public string SlAllowedHosts { get; set; } = "";
    public bool SlIgnoreCertValidation { get; set; } = false;
    public int SlMaxResponseChars { get; set; } = 200_000;
}

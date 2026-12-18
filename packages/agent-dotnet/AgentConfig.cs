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

    // SAP DI API (opcional). Clientes que só têm o client 32-bit (ex.: Mservice, B1 9.2 + SQL Server)
    // não têm Service Layer: a operação de documento e de cadastro passa pelo ERP via COM in-proc.
    // DiApiEnabled=false (default) desliga o recurso — o agente nem anuncia a capability "di_api",
    // então o brain recusa antes de qualquer round-trip. Vazio ≠ ligado de propósito: um config
    // incompleto nunca abre superfície de escrita no ERP.
    public bool DiApiEnabled { get; set; } = false;
    public string DiApiServer { get; set; } = "";
    public string DiApiCompanyDb { get; set; } = "";
    public string DiApiUserName { get; set; } = "";
    public string DiApiPassword { get; set; } = "";
    // Nome do SDK BoDataServerTypes (dst_MSSQL2008 …) ou o inteiro. Vazio = não opinar, deixa o default
    // do registro decidir.
    public string DiApiDbType { get; set; } = "";
    public string DiApiLanguage { get; set; } = "";
    public string DiApiLicenseServer { get; set; } = "";
    // URL do SLD no caminho HANA (host:port ou https://host:port). Separado do LicenseServer porque o
    // listener do SLD é TLS e exige esquema; LicenseServer é host:port cru, sem esquema.
    public string DiApiSldServer { get; set; } = "";
    public bool DiApiUseTrusted { get; set; } = false;
    public string DiApiDbUserName { get; set; } = "";
    public string DiApiDbPassword { get; set; } = "";
    // Orçamento do call COM. Tem de ficar abaixo do timeout do relay do brain (70s), senão quem chega
    // primeiro é o brain e o agente fica sem dizer se a operação está ou não em voo.
    public int DiApiTimeoutMs { get; set; } = 60_000;
    public int DiApiMaxRows { get; set; } = 200;
    public int DiApiMaxResponseChars { get; set; } = 200_000;

    /// <summary>
    /// Cópia com os campos de ENDEREÇO da DI API trocados, deixando a credencial intacta. Serve ao
    /// comando "connect": sem ele, testar um formato de Server/SLD custa uma edição de
    /// appsettings.json + net stop/start na caixa do cliente, e foi assim que 28 variações viraram
    /// dias. Null em um campo = mantém o valor do arquivo.
    /// </summary>
    public AgentConfig WithDiAddressOverrides(string? server = null, string? companyDb = null, string? dbType = null,
        string? language = null, string? licenseServer = null, string? sldServer = null, bool? useTrusted = null)
    {
        // Rasa de propósito: os campos substituídos são string/bool e nada aqui é mutável por referência.
        var c = (AgentConfig)MemberwiseClone();
        if (server is not null) c.DiApiServer = server;
        if (companyDb is not null) c.DiApiCompanyDb = companyDb;
        if (dbType is not null) c.DiApiDbType = dbType;
        if (language is not null) c.DiApiLanguage = language;
        if (licenseServer is not null) c.DiApiLicenseServer = licenseServer;
        if (sldServer is not null) c.DiApiSldServer = sldServer;
        if (useTrusted is not null) c.DiApiUseTrusted = useTrusted.Value;
        return c;
    }
}

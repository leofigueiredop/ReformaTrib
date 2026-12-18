using System.Runtime.Versioning;

namespace Rnv.McpAgent.DiApi;

/// <summary>
/// Único lugar que escreve propriedades no Company ANTES do Connect. Portado de
/// DynamikOS/b1-connector/agent/Sap/CompanySetup.cs (SOMENTE LEITURA), lido pela config do agente.
///
/// Existe separado para que a sonda (packages/di-probe) e o serviço apliquem exatamente a mesma
/// sequência — se divergirem, "conectou na sonda" não diz nada sobre o serviço.
///
/// O Company não é superfície fixa: o SAPbobsCOM registrado na caixa decide quais membros existem.
/// Dos obrigatórios (Server/CompanyDB/UserName/Password) o Connect não sobrevive sem; dos opcionais,
/// o que falta é anotado e pulado — e o Connect responde com o erro dele, que é o fato que interessa.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class CompanySetup
{
    /// <summary>Devolve os nomes dos membros que este registro do DI API não expõe (para log).</summary>
    public static List<string> Apply(object company, AgentConfig cfg)
    {
        var skipped = new List<string>();

        Com.Set(company, "Server", cfg.DiApiServer);
        Com.Set(company, "CompanyDB", cfg.DiApiCompanyDb);
        Com.Set(company, "UserName", cfg.DiApiUserName);
        Com.Set(company, "Password", cfg.DiApiPassword);

        // Vazio = não opinar: deixa o default do registro. Informado, resolve nome do SDK ou inteiro.
        var isHana = false;
        if (!string.IsNullOrWhiteSpace(cfg.DiApiDbType))
        {
            var dst = BoEnums.Resolve(BoEnums.DataServerTypes, cfg.DiApiDbType, "Agent:DiApiDbType");
            isHana = dst == BoEnums.DataServerTypes["dst_HANADB"];
            if (!Com.TrySet(company, "DbServerType", dst)) skipped.Add("DbServerType");
        }
        else skipped.Add("DbServerType (vazio na config)");

        if (!string.IsNullOrWhiteSpace(cfg.DiApiLanguage))
        {
            if (!Com.TrySet(company, "language", BoEnums.Resolve(BoEnums.Languages, cfg.DiApiLanguage, "Agent:DiApiLanguage")))
                skipped.Add("language");
        }

        // A doc chama o membro de "UseTrusted"; "UseTrustedConnection" é o nome que circula em exemplo
        // .NET antigo. Nenhum dos dois é obrigatório — o default já é login SQL.
        var trustedSet = Com.TrySet(company, "UseTrusted", cfg.DiApiUseTrusted)
            || Com.TrySet(company, "UseTrustedConnection", cfg.DiApiUseTrusted);
        if (!trustedSet) skipped.Add("UseTrusted");

        if (cfg.DiApiUseTrusted && !trustedSet && string.IsNullOrWhiteSpace(cfg.DiApiDbUserName))
        {
            // Sem o membro não há como pedir conexão confiável; sem usuário SQL também não há plano B.
            // Diz isso em vez de deixar o Connect devolver "-5002" seco.
            throw new DiApiException(Com.DispUnknownName,
                "este Company não expõe \"UseTrusted\" e Agent:DiApiDbUserName está vazio — " +
                "informe o usuário do SQL Server na config do agente (ou desligue DiApiUseTrusted).");
        }

        // Conexão confiável só existe se o membro existir; caso contrário o login é o do SQL.
        // Vazio na config = não enviar nada: setar "" é afirmar "senha vazia", e omitir deixa o registro
        // decidir. A sonda (packages/di-probe/Program.cs, ApplyPreConnect) já fazia assim; o serviço não.
        if (!cfg.DiApiUseTrusted || !trustedSet)
        {
            if (!string.IsNullOrWhiteSpace(cfg.DiApiDbUserName)
                && !Com.TrySet(company, "DbUserName", cfg.DiApiDbUserName)) skipped.Add("DbUserName");
            if (!string.IsNullOrWhiteSpace(cfg.DiApiDbPassword)
                && !Com.TrySet(company, "DbPassword", cfg.DiApiDbPassword)) skipped.Add("DbPassword");
        }

        // Os dois são endereços diferentes e com formas diferentes: LicenseServer é "host:port" cru,
        // SLDServer é URL. No HANA só o SLD entrega a empresa e a licença — ver comentário no ramo.
        if (isHana)
        {
            var sld = EffectiveSldUrl(cfg);
            if (sld.Length > 0)
            {
                if (!Com.TrySet(company, "SLDServer", sld)) skipped.Add("SLDServer");
            }
            else skipped.Add("SLDServer (Agent:DiApiSldServer vazio)");

            // SDK 10.0 marca "LicenseServer" obsoleto desde 9.2 PL05 em favor de "SLDServer"; vai mesmo
            // assim, e o registro decide qual existe.
            if (!string.IsNullOrWhiteSpace(cfg.DiApiLicenseServer)
                && !Com.TrySet(company, "LicenseServer", cfg.DiApiLicenseServer)) skipped.Add("LicenseServer");
        }
        else if (!string.IsNullOrWhiteSpace(cfg.DiApiLicenseServer))
        {
            // Medido em campo (15/12, PowerShell x86, caixa 9.2): com "SLDServer" = host:30000 o Connect
            // devolve -10 ("não foi possível encontrar o nome do recurso") porque o SLD daquela 9.2 é o
            // ServerToolsDeployment em :30001. Com "LicenseServer" a licença passa e o erro real aparece.
            if (!Com.TrySet(company, "LicenseServer", cfg.DiApiLicenseServer)
                && !Com.TrySet(company, "SLDServer", cfg.DiApiLicenseServer))
                skipped.Add("LicenseServer/SLDServer");
        }

        return skipped;
    }

    /// <summary>O valor que este agente envia a "SLDServer"; "" = não envia. Echo no status para provar
    /// de fora o que a config produziu, sem console na caixa.</summary>
    public static string EffectiveSldUrl(AgentConfig cfg) =>
        string.IsNullOrWhiteSpace(cfg.DiApiSldServer) ? "" : NormalizeSldUrl(cfg.DiApiSldServer);

    /// <summary>
    /// O listener do SLD é TLS (medido 17/12: pedido em texto plano devolve 400 "This combination of
    /// host and port requires TLS") e o próprio SLDDATA registra a URL com esquema. Sem esquema o DI API
    /// fala plano, a consulta à empresa morre antes de qualquer credencial e o Connect devolve -132 com
    /// mensagem vazia — que é exatamente o sintoma que nenhum campo do Company mudava.
    /// </summary>
    public static string NormalizeSldUrl(string value)
    {
        var v = value.Trim();
        // IndexOf em vez de Contains(string, StringComparison): a sobrecarga não existe no net48.
        return v.IndexOf("://", StringComparison.Ordinal) >= 0 ? v : "https://" + v;
    }
}

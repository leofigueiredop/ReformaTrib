// Nomes e inteiros das enums SAPbobsCOM usados pelos comandos DI API.
// Portado de /Users/leofigueiredo/DynamikOS/b1-connector/agent/Sap/BoEnums.cs (SOMENTE LEITURA).
// Os valores foram verificados no SDK Help oficial (help.sap.com, SAP B1 SDK) por aquele projeto e
// checam em campo na caixa do cliente. Aceita nome do SDK OU inteiro: se a versão registrada da
// cliente tiver um membro fora desta lista, o inteiro passa direto para o COM — a lista é conforto,
// não allowlist.
namespace Rnv.McpAgent.DiApi;

internal static class BoEnums
{
    // BoDataServerTypes — SQL Server 2008 = 6 (o alvo da Mservice: B1 9.2 + SQL Server).
    public static readonly Dictionary<string, int> DataServerTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dst_MSSQL2005"] = 4,
        ["dst_MSSQL2008"] = 6,
        ["dst_MSSQL2012"] = 7,
        ["dst_MSSQL2014"] = 8,
        ["dst_HANADB"] = 9,
        ["dst_MSSQL2016"] = 10,
        ["dst_MSSQL2017"] = 11,
        ["dst_MSSQL2019"] = 15,
        ["dst_MSSQL2022"] = 17,
    };

    // BoObjectTypes — subconjunto comum; qualquer inteiro é aceito além destes.
    // ATENÇÃO: BoRecordset = 300 (3 é oBanks) — erro clássico de digitação.
    public static readonly Dictionary<string, int> ObjectTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BoRecordset"] = 300,
        ["BoRecordsetEx"] = 301,
        ["BoBridge"] = 305,
        ["oChartOfAccounts"] = 1,
        ["oBusinessPartners"] = 2,
        ["oBanks"] = 3,
        ["oItems"] = 4,
        ["oVatGroups"] = 5,
        ["oPriceLists"] = 6,
        ["oSpecialPrices"] = 7,
        ["oBusinessPartnerGroups"] = 10,
        ["oUsers"] = 12,
        ["oInvoices"] = 13,
        ["oCreditNotes"] = 14,
        ["oDeliveryNotes"] = 15,
        ["oReturns"] = 16,
        ["oOrders"] = 17,
        ["oPurchaseInvoices"] = 18,
        ["oPurchaseCreditNotes"] = 19,
        ["oPurchaseDeliveryNotes"] = 20,
        ["oPurchaseReturns"] = 21,
        ["oPurchaseOrders"] = 22,
        ["oQuotations"] = 23,
        ["oIncomingPayments"] = 24,
        ["oJournalEntries"] = 30,
        ["oContacts"] = 33,
        ["oPaymentTermsTypes"] = 40,
        ["oManufacturers"] = 43,
        ["oVendorPayments"] = 46,
        ["oShippingTypes"] = 49,
        ["oItemGroups"] = 52,
        ["oSalesPersons"] = 53,
        ["oInventoryGenEntry"] = 59,
        ["oInventoryGenExit"] = 60,
        ["oWarehouses"] = 64,
        ["oProductTrees"] = 66,
        ["oStockTransfer"] = 67,
        ["oWorkOrders"] = 68,
        ["oDrafts"] = 112,
        ["oAdditionalExpenses"] = 125,
        ["oSalesTaxCodes"] = 128,
        ["oUserFields"] = 152,
        ["oUserTables"] = 153,
        ["oUserQueries"] = 160,
        ["oEmployeesInfo"] = 171,
        ["oCustomerEquipmentCards"] = 176,
        ["oServiceContracts"] = 190,
        ["oServiceCalls"] = 191,
        ["oProductionOrders"] = 202,
        ["oDownPayments"] = 203,
        ["oPurchaseDownPayments"] = 204,
        ["oUserObjectsMD"] = 206,
        ["oAttachments2"] = 221,
        ["oBusinessPlaces"] = 247,
        ["oNotaFiscalCFOP"] = 258,
        ["oNotaFiscalCST"] = 259,
        ["oNotaFiscalUsage"] = 260,
        ["oBPFiscalRegistryID"] = 278,
    };

    // BoSuppLangs — subconjunto comum.
    public static readonly Dictionary<string, int> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ln_English"] = 3,
        ["ln_Portuguese"] = 19,
        ["ln_Portuguese_Br"] = 29,
        ["ln_Spanish"] = 23,
        ["ln_Spanish_La"] = 25,
    };

    public static int Resolve(Dictionary<string, int> map, object? nameOrInt, string what)
    {
        switch (nameOrInt)
        {
            case int i:
                return i;
            case long l:
                return checked((int)l);
            case string s when int.TryParse(s, out var n):
                return n;
            case string s when map.TryGetValue(s.Trim(), out var v):
                return v;
            case string s:
                throw new ArgumentException($"{what} desconhecido: '{s}'. Use um nome do SDK SAPbobsCOM ou o valor inteiro.");
            default:
                throw new ArgumentException($"{what} obrigatório (nome ou inteiro).");
        }
    }
}

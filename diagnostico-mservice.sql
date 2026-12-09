-- Diagnostico da reforma tributaria - SAP B1 9.2 + add-on Skill (Triple One) - MService
-- Somente leitura: so SELECT e PRINT. No SSMS: Consulta > Opcoes de Consulta > Resultados > Em Texto (Ctrl+T).
-- LOCK_TIMEOUT 5000 protege a caixa, nao os dados: se uma consulta esbarrar em bloqueio do SAP, ela falha em 5 s em vez de esperar.
-- Parte A: itens que rodaram na base de testes em 09/12/2026. Parte B: itens ainda nao executados.
-- 10.4 a 10.8 varrem a TAX1 inteira (2.638.706 linhas na base de testes): de 1 a 3 minutos no total.
SET LOCK_TIMEOUT 5000;
SET DEADLOCK_PRIORITY LOW;

-- ===================== PARTE A - RODOU NA BASE DE TESTES EM 09/12/2026 =====================

PRINT '===== 9.0 COLUNAS REAIS DAS TABELAS DE IMPOSTO';
SELECT o.name AS Tabela, c.name AS Coluna, ty.name AS Tipo
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types  ty ON ty.user_type_id = c.user_type_id
WHERE o.type = 'U' AND o.name IN ('TAX1','OSTC','OVTM','OVTG','OVTP','OVTR','@SKILL_TRIB_01','@SKILL_TRIB_02','@SKILL_TRIB_CFG','@SKILL_IBPT_ALIQ','@SS_IBPT','@SOS_DEFINE_IMPOSTO','@SOS_DEF_IMP_NCM')
ORDER BY o.name, c.column_id;

PRINT '===== 9.1 ONDE MORA A DEFINICAO (tabelas pequenas com coluna de codigo/taxa)';
SELECT o.name AS Tabela, c.name AS Coluna,
       (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = o.object_id AND p.index_id IN (0,1)) AS LinhasAprox
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
WHERE o.type = 'U' AND c.name IN ('TaxCode','TaxRate','TaxType','Aliquota','PercAliq','U_TX_cclas','U_TX_cclasstr')
ORDER BY LinhasAprox, o.name;

PRINT '===== 9.4 CODIGOS SEM NENHUMA COMPOSICAO (descricao promete, cadastro nao tem)';
IF EXISTS (SELECT 1 FROM sys.objects WHERE name = 'OSTC')
    EXEC(N'SELECT TOP 100 m.Code AS Codigo, m.Name AS Descricao FROM OSTC m
           WHERE NOT EXISTS (SELECT 1 FROM TAX1 t WHERE t.TaxCode = m.Code)');

PRINT '===== 10.1 SUPERFICIE DO SKILL: TABELAS COM CAMPOS U_Sk';
SELECT o.name AS Tabela, COUNT(*) AS ColunasU_Sk
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
WHERE o.type = 'U' AND c.name LIKE 'U[_]Sk%'
GROUP BY o.name ORDER BY COUNT(*) DESC;

PRINT '===== 10.2 OS CAMPOS DA REFORMA, NOME POR NOME';
SELECT o.name AS Tabela, c.name AS Coluna, ty.name AS Tipo, c.max_length AS Tam
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types  ty ON ty.user_type_id = c.user_type_id
WHERE o.type = 'U' AND (c.name LIKE 'U[_]Sk%CTrib%' OR c.name LIKE 'U[_]Sk%Ali%' OR c.name LIKE 'U[_]Sk%IBS%'
     OR c.name LIKE 'U[_]Sk%CBS%' OR c.name LIKE 'U[_]Sk%Red%' OR c.name LIKE 'U[_]Sk%Vig%' OR c.name LIKE 'U[_]Sk%Class%')
ORDER BY o.name, c.name;

PRINT '===== 10.3 FORMULA DO CODIGO: OSTA / OTFC / TFC1';
SELECT o.name AS Tabela, c.name AS Coluna, ty.name AS Tipo
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types  ty ON ty.user_type_id = c.user_type_id
WHERE o.name IN ('OSTA','OTFC','TFC1') ORDER BY o.name, c.column_id;
IF EXISTS (SELECT 1 FROM sys.objects WHERE name = 'OTFC') EXEC(N'SELECT TOP 20 * FROM OTFC');
IF EXISTS (SELECT 1 FROM sys.objects WHERE name = 'TFC1') EXEC(N'SELECT TOP 20 * FROM TFC1');

PRINT '===== 10.4 CLASSIFICACAO NA EMISSAO (TAX1.U_SkCTrib)';
IF COL_LENGTH('TAX1','U_SkCTrib') IS NOT NULL
    EXEC(N'SELECT COUNT(*) AS LinhasTax1,
                  SUM(CASE WHEN U_SkCTrib IS NULL OR LTRIM(RTRIM(U_SkCTrib)) = '''' THEN 1 ELSE 0 END) AS SemClassif,
                  SUM(CASE WHEN U_SkCTribR IS NULL OR LTRIM(RTRIM(U_SkCTribR)) = '''' THEN 1 ELSE 0 END) AS SemClassifR,
                  COUNT(DISTINCT TaxCode) AS CodigosEmitidos,
                  MIN(ValueDate) AS VigenciaMin, MAX(ValueDate) AS VigenciaMax
           FROM TAX1');
ELSE PRINT '(U_SkCTrib ausente em TAX1)';

PRINT '===== 10.5 DESCRICAO x ALIQUOTA, SO OS CODIGOS QUE RODAM';
IF COL_LENGTH('TAX1','VatPercent') IS NOT NULL
    EXEC(N'SELECT TOP 100 m.Code AS Codigo, m.Name AS Descricao, m.Rate AS TaxaNoCadastro,
                  a.Linhas AS LinhasEmitidas, a.AliqMin, a.AliqMax, a.AliqDistintas
           FROM OSTC m
           JOIN (SELECT TaxCode, COUNT(*) AS Linhas, MIN(VatPercent) AS AliqMin, MAX(VatPercent) AS AliqMax,
                        COUNT(DISTINCT VatPercent) AS AliqDistintas
                 FROM TAX1 GROUP BY TaxCode) a ON a.TaxCode = m.Code
           ORDER BY a.Linhas DESC');

PRINT '===== 10.6 CODIGO COM MAIS DE UMA ALIQUOTA PARA O MESMO TIPO';
IF COL_LENGTH('TAX1','VatPercent') IS NOT NULL
    EXEC(N'SELECT TOP 150 TaxCode AS Codigo, TaxType AS Tipo, COUNT(*) AS Linhas,
                  MIN(VatPercent) AS AliqMin, MAX(VatPercent) AS AliqMax,
                  COUNT(DISTINCT VatPercent) AS AliqDistintas
           FROM TAX1 GROUP BY TaxCode, TaxType
           HAVING COUNT(DISTINCT VatPercent) > 1
           ORDER BY COUNT(DISTINCT VatPercent) DESC, COUNT(*) DESC');

PRINT '===== 10.8 IBPT DO ADD-ON: QUEM MANDA E ATE QUANDO VALE';
IF EXISTS (SELECT 1 FROM sys.objects WHERE name = '@SKILL_IBPT_ALIQ')
    EXEC(N'SELECT COUNT(*) AS Linhas, MIN(U_VigenciaInicio) AS InicioMin, MAX(U_VigenciaFim) AS FimMax,
                  SUM(CASE WHEN U_VigenciaFim >= ''2026-12-01'' AND U_VigenciaFim <= ''2026-12-31'' THEN 1 ELSE 0 END) AS TerminaDez2026,
                  COUNT(DISTINCT U_Versao) AS Versoes, COUNT(DISTINCT U_Codigo) AS CodigoIBPT
           FROM [@SKILL_IBPT_ALIQ]');

PRINT '===== 11.4 UDO DO REFORMA: RESUMO';
SELECT SUM(CASE WHEN u.Linhas = 0  THEN 1 ELSE 0 END) AS TabelasVazias,
       SUM(CASE WHEN u.Linhas > 0  THEN 1 ELSE 0 END) AS TabelasComDado,
       SUM(u.Linhas) AS LinhasNoTotal
FROM (SELECT o.object_id, SUM(p.rows) AS Linhas
      FROM sys.objects o
      JOIN sys.partitions p ON p.object_id = o.object_id AND p.index_id IN (0,1)
      WHERE o.type = 'U'
        AND (o.name LIKE '@SKILL[_]%' OR o.name LIKE '@SKL%' OR o.name LIKE '@SOS[_]%')
      GROUP BY o.object_id) u;

-- ===================== PARTE B - AINDA NAO EXECUTADO =====================

PRINT '===== 11.1 CADERNO: OSTC x OSTA (contagem e sobreposicao)';
SELECT (SELECT COUNT(*) FROM OSTC) AS CodigosOSTC,
       (SELECT COUNT(*) FROM OSTA) AS CodigosOSTA,
       (SELECT COUNT(*) FROM OSTC c JOIN OSTA a ON a.Code = c.Code) AS MesmoCodigoNasDuas;

PRINT '===== 11.2 OSTC: U_Sk preenchidos no cadastro';
EXEC(N'SELECT COUNT(*) AS Codigos,
             SUM(CASE WHEN NULLIF(LTRIM(RTRIM(U_SkCTrib)),'''') IS NOT NULL THEN 1 ELSE 0 END) AS ComCTrib,
             SUM(CASE WHEN NULLIF(LTRIM(RTRIM(U_SkCTribR)),'''') IS NOT NULL THEN 1 ELSE 0 END) AS ComCTribR,
             SUM(CASE WHEN U_SkAliReg IS NOT NULL AND U_SkAliReg <> 0 THEN 1 ELSE 0 END) AS ComAliqReg,
             SUM(CASE WHEN U_SkRedAli IS NOT NULL AND U_SkRedAli <> 0 THEN 1 ELSE 0 END) AS ComRedAli,
             SUM(CASE WHEN NULLIF(LTRIM(RTRIM(U_SkMotRed)),'''') IS NOT NULL THEN 1 ELSE 0 END) AS ComMotRed
      FROM OSTC');

PRINT '===== 11.3 OSTA: U_Sk preenchidos no cadastro';
IF EXISTS (SELECT 1 FROM sys.objects WHERE name = 'OSTA')
    EXEC(N'SELECT COUNT(*) AS Codigos,
                 SUM(CASE WHEN NULLIF(LTRIM(RTRIM(U_SkCTrib)),'''') IS NOT NULL THEN 1 ELSE 0 END) AS ComCTrib,
                 SUM(CASE WHEN U_SkAliReg IS NOT NULL AND U_SkAliReg <> 0 THEN 1 ELSE 0 END) AS ComAliqReg,
                 SUM(CASE WHEN U_SkAlInt IS NOT NULL AND U_SkAlInt <> 0 THEN 1 ELSE 0 END) AS ComAlInt,
                 MIN(Rate) AS RateMin, MAX(Rate) AS RateMax
          FROM OSTA');

PRINT '===== 11.4b UDOS COM DADO (TOP 40)';
SELECT TOP 40 o.name AS Tabela, SUM(p.rows) AS Linhas
FROM sys.objects o
JOIN sys.partitions p ON p.object_id = o.object_id AND p.index_id IN (0,1)
WHERE o.type = 'U' AND o.name LIKE '@[_]%'
GROUP BY o.name
HAVING SUM(p.rows) > 0
ORDER BY SUM(p.rows) DESC;

PRINT '===== 11.5 ONDE MORA O 0,9/0,1: CODIGOS R NO CADASTRO';
EXEC(N'SELECT TOP 40 Code, Name, Rate, TfcId, TaxIcms, IsItmLevel, IsSystem, Lock
      FROM OSTC WHERE Name LIKE ''%CBS%'' OR Name LIKE ''%IBS%'' ORDER BY Code');

PRINT '===== 11.6 TIPOS DE IMPOSTO EM TAX1 (interpreta o 10.6)';
EXEC(N'SELECT TaxType AS Tipo, COUNT(*) AS Linhas, MIN(VatPercent) AS AliqMin,
             MAX(VatPercent) AS AliqMax, COUNT(DISTINCT VatPercent) AS AliqDistintas,
             SUM(CASE WHEN VatPercent IS NULL THEN 1 ELSE 0 END) AS AliqNula
      FROM TAX1 GROUP BY TaxType ORDER BY COUNT(*) DESC');

PRINT '===== 11.7 TAX1: OS CAMPOS DE ALIQUOTA DO SKILL ESTAO PREENCHIDOS?';
EXEC(N'SELECT COUNT(*) AS Linhas,
             SUM(CASE WHEN U_SkAliReg IS NOT NULL AND U_SkAliReg <> 0 THEN 1 ELSE 0 END) AS ComAliqReg,
             SUM(CASE WHEN U_SkAliEf  IS NOT NULL AND U_SkAliEf  <> 0 THEN 1 ELSE 0 END) AS ComAliqEfet,
             SUM(CASE WHEN U_SkAlInt  IS NOT NULL AND U_SkAlInt  <> 0 THEN 1 ELSE 0 END) AS ComAliqInt,
             SUM(CASE WHEN U_SkRedAli IS NOT NULL AND U_SkRedAli <> 0 THEN 1 ELSE 0 END) AS ComRedAli,
             SUM(CASE WHEN VatPercent IS NULL THEN 1 ELSE 0 END) AS VatNulo
      FROM TAX1');

PRINT '===== 11.8 DESCRICAO x RATE x EMITIDO, COM CONTAGEM CHEIA';
EXEC(N'SELECT COUNT(*) AS CodigosNoCadastro,
             SUM(CASE WHEN m.Name LIKE ''%IBS%'' OR m.Name LIKE ''%CBS%'' THEN 1 ELSE 0 END) AS CitaIBSCBS,
             SUM(CASE WHEN ISNULL(u.Linhas,0) = 0 THEN 1 ELSE 0 END) AS NuncaEmitido,
             SUM(CASE WHEN (m.Name LIKE ''%IBS%'' OR m.Name LIKE ''%CBS%'') AND ISNULL(u.Linhas,0) = 0 THEN 1 ELSE 0 END) AS CitaESemEmissao
      FROM OSTC m
      LEFT JOIN (SELECT TaxCode, COUNT(*) AS Linhas FROM TAX1 GROUP BY TaxCode) u ON u.TaxCode = m.Code');

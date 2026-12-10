-- Residuo dos testes de escrita de 2026-12-10 -- SOMENTE schema 98ONETESTE (base de teste)
-- Rodar o SELECT primeiro, conferir linha por linha, depois os DELETE.

SELECT 'OSTC' AS tabela, "Code" AS chave, "Name" AS desc_ FROM "98ONETESTE"."OSTC" WHERE "Code" LIKE 'ZZTEST%'
UNION ALL SELECT 'OSTA', "Code", "Name" FROM "98ONETESTE"."OSTA" WHERE "Code" LIKE 'ZZTEST%'
UNION ALL SELECT 'OTFC', CAST("AbsId" AS NVARCHAR), "Code" FROM "98ONETESTE"."OTFC" WHERE "Code" LIKE 'ZZTEST%'
UNION ALL SELECT 'TCD3', CAST("AbsId" AS NVARCHAR), "TaxCode" FROM "98ONETESTE"."TCD3" WHERE "TaxCode" LIKE 'ZZTEST%'
UNION ALL SELECT 'AliquotaPadrao', CAST("Id" AS NVARCHAR), CAST("TipoAliquotaId" AS NVARCHAR) FROM "98ONETESTE"."AliquotaPadrao" WHERE "Id" = 6;

-- OTFC.AbsId 85253 = familia criada pelo teste ZZTEST03; outros AbsId com Code ZZTEST% =
-- orfaos da tentativa anterior (ZZTEST02) que inseriu a familia e falhou no TFC1.
DELETE FROM "98ONETESTE"."TFC1" WHERE "TfcId" IN (SELECT "AbsId" FROM "98ONETESTE"."OTFC" WHERE "Code" LIKE 'ZZTEST%');
DELETE FROM "98ONETESTE"."OTFC"  WHERE "Code" LIKE 'ZZTEST%';
DELETE FROM "98ONETESTE"."TCD3"  WHERE "TaxCode" LIKE 'ZZTEST%';
DELETE FROM "98ONETESTE"."OSTA"  WHERE "Code" LIKE 'ZZTEST%';
DELETE FROM "98ONETESTE"."OSTC"  WHERE "Code" LIKE 'ZZTEST%';
DELETE FROM "98ONETESTE"."AliquotaPadrao" WHERE "Id" = 6;
COMMIT;

-- Limpieza pedida tras el informe del bot QA. Base: zf.
-- Quita los 6 pasajes muertos del mapa 1051 (RiskIsland): ese mapa no tiene casillas de portal
-- y los destinos (cq_portal) quedan fuera de su tamano (456x456), asi que nadie puede usarlos.
USE zf;

DELETE FROM cq_passway
WHERE id BETWEEN 300 AND 305 AND mapid = 1051;

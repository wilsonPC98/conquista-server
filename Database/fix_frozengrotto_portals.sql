-- Destinos para los 4 portales de FrozenGrotto que el mapa dibuja y cq_passway no tenia
-- (hoy mandan al jugador a Twin City con "Portal idx not found"). Base: zf.
-- Cada INSERT solo se aplica si no existe ya esa fila (mapid + passway_idx) y si el destino existe en cq_portal.
-- Los destinos se dedujeron del patron de las otras filas del laberinto; abajo va la confianza de cada uno.
USE zf;

-- 1) FrozenGrotto5 (2055), casilla 12 en (312,32).  CONFIANZA ALTA.
--    Las casillas 0..15 de este mapa llevan todas a la salida del laberinto (cq_portal 2055 #1 = 500,509); solo faltaba la 12.
INSERT INTO cq_passway (mapid, passway_idx, passway_mapid, passway_mapportal)
SELECT 2055, 12, 2055, 1 FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_passway WHERE mapid = 2055 AND passway_idx = 12)
  AND EXISTS (SELECT 1 FROM cq_portal WHERE mapid = 2055 AND portal_idx = 1);

-- 2) FrozenGrotto4 (2054), casilla 1 en (269,377).  CONFIANZA MEDIA-ALTA.
--    Ningun pasaje lleva a FrozenGrotto5 desde fuera; esta es la unica casilla libre que puede ser la subida al nivel 5.
--    Destino: el inicio de FrozenGrotto5 (cq_portal 2055 #1 = 500,509).
INSERT INTO cq_passway (mapid, passway_idx, passway_mapid, passway_mapportal)
SELECT 2054, 1, 2055, 1 FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_passway WHERE mapid = 2054 AND passway_idx = 1)
  AND EXISTS (SELECT 1 FROM cq_portal WHERE mapid = 2055 AND portal_idx = 1);

-- 3) FrozenGrotto3 (1999), casilla 9 en (739,505).  CONFIANZA MEDIA.
--    cq_passway tiene la casilla 7 de este mapa (vuelve al inicio, cq_portal 1999 #15 = 410,484) pero el mapa no dibuja
--    ninguna casilla 7: parece la misma casilla con otro numero. Se le da el mismo destino que la 7.
INSERT INTO cq_passway (mapid, passway_idx, passway_mapid, passway_mapportal)
SELECT 1999, 9, 1999, 15 FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_passway WHERE mapid = 1999 AND passway_idx = 9)
  AND EXISTS (SELECT 1 FROM cq_portal WHERE mapid = 1999 AND portal_idx = 15);

-- 4) FrozenGrotto5 (2055), casilla 41 en (549,576).  CONFIANZA BAJA.
--    No hay patron claro. Se manda al inicio del nivel (cq_portal 2055 #1) para que el jugador no sea expulsado a Twin City.
--    Si sabes que debe llevar a otro sitio, cambia el 1 por el id de portal correcto.
INSERT INTO cq_passway (mapid, passway_idx, passway_mapid, passway_mapportal)
SELECT 2055, 41, 2055, 1 FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_passway WHERE mapid = 2055 AND passway_idx = 41)
  AND EXISTS (SELECT 1 FROM cq_portal WHERE mapid = 2055 AND portal_idx = 1);

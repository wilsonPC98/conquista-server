-- Mapas donde servidor y cliente cargan archivos distintos (suite "Cliente vs servidor"). Base: zf.
USE zf;

-- Mapa 7003 (WaterPkWar, Class Pk Map): usa mapdoc 1731, que en el cliente es fairylandPK-03,
-- pero el servidor carga fairylandPK-04.DMap. Las dos versiones difieren en ~8% de las casillas, asi que el jugador
-- veria paredes que no existen para el servidor (y al reves).
-- El mapa 7002 tambien usa fairylandPK-04 y su mapdoc es 1732 (fairylandPK-04 en el cliente): se alinea 7003 igual.
UPDATE cq_map SET mapdoc = 1732
WHERE id = 7003 AND mapdoc = 1731;

-- Mapa 1067: no se toca. Servidor = qiling-z.DMap, cliente = 09Christmas02, pero ningun portal, NPC ni generador usa ese mapa.

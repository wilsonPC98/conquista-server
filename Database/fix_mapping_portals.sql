-- Correcciones de datos halladas por el bot QA (suite Mapeo). Base: zf.
-- Cada UPDATE solo cambia la fila si todavia tiene el valor viejo (se puede ejecutar mas de una vez).
USE zf;

-- 1) Mapa 1217 (adv.z.>7.2): cq_map.file_name decia mine-four.DMap (184x184), pero su mapdoc es 1075
--    (que usa newcanyon.DMap, 1000x1000) y es el mapa que dibuja el cliente. Su portal (363,13) y su punto
--    de revivir (448,272) solo existen en newcanyon. Se corrige el archivo del mapa:
UPDATE cq_map SET file_name = 'newcanyon.DMap'
WHERE id = 1217 AND file_name = 'mine-four.DMap';

--    Version anterior de este script movio el portal #501 a (156,93), que era una casilla de mine-four.
--    Ese valor es pared en newcanyon: se devuelve al original (363,13).
UPDATE cq_portal SET portal_x = 363, portal_y = 13
WHERE id = 573 AND mapid = 1217 AND portal_idx = 0 AND portal_x = 156 AND portal_y = 93;

-- 2) Generador #9349 (LavaBeast, FrozenGrotto5 2055): zona 1x1 en (1,1), el boss no aparecia.
--    Nueva zona 20x20 en (90,262): 394 de 400 casillas caminables, igual que los otros generadores del mapa.
UPDATE cq_generator SET bound_x = 90, bound_y = 262, bound_cx = 20, bound_cy = 20
WHERE id = 9349 AND mapid = 2055 AND bound_x = 1 AND bound_y = 1;

-- 3) OPCIONAL (quitar los "--" para usarlo): portales #300-#305 del mapa 1051 (RiskIsland).
--    El mapa mide 456x456, no tiene casillas de portal y los destinos (p. ej. 244,527) estan fuera del mapa.
--    Son filas muertas; el servidor nunca las usa. Se pueden borrar:
-- DELETE FROM cq_passway WHERE id BETWEEN 300 AND 305 AND mapid = 1051;

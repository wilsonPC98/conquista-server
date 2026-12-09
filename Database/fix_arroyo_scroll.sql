-- ArroyoScroll (1060039) apuntaba a la accion 5043600, que no existia: se pagaba y no teletransportaba.
-- No hay un mapa "Arroyo" en la base: se deja como puerta a Twin City (1002 430 378), igual que TwinCityGate.
INSERT INTO cq_action (id, id_next, id_nextfail, type, data, param)
SELECT 5043600, 5043601, 0, 1004, 0, '1002 430 378' FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_action WHERE id = 5043600);
INSERT INTO cq_action (id, id_next, id_nextfail, type, data, param)
SELECT 5043601, 0, 0, 1003, 0, '1002 430 378' FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM cq_action WHERE id = 5043601);

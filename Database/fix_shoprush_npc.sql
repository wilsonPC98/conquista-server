-- Twin City tenia 3 NPC casi iguales (GarmentShoppingRush 455, AccessoriesShoppingRush 456, MountShoppingRush 457),
-- los tres con el aspecto "WarriorGod". Se deja UNO (455) mirando de frente al jugador (direccion 7 = SUR,
-- igual que MonkZhen en la sala de profesiones: lookface = modelo*10 + direccion) y se le pasan las
-- mercancias de los otros dos para no perder nada de lo que se vendia. Se puede repetir sin duplicar.
INSERT INTO cq_goods (ownerid, itemtype, moneytype, monopoly)
SELECT 455, g.itemtype, g.moneytype, g.monopoly FROM cq_goods g
WHERE g.ownerid IN (456, 457)
  AND NOT EXISTS (SELECT 1 FROM cq_goods x WHERE x.ownerid = 455 AND x.itemtype = g.itemtype)
GROUP BY g.itemtype, g.moneytype, g.monopoly;
UPDATE cq_npc SET lookface = 50067 WHERE id = 455;
DELETE FROM cq_goods WHERE ownerid IN (456, 457);
DELETE FROM cq_npc WHERE id IN (456, 457);

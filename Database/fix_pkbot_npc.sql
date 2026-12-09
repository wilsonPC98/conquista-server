-- Sala de practica PK contra bot: NPC "PkBotMaster" (id 60500) en Twin City, en (456,395), de frente al jugador.
-- lookface = modelo*10 + direccion (7 = SUR). Modelo 5000 = guerrero (igual que el NPC de disfraces).
-- Se puede repetir sin duplicar. La logica (dialogo, bot, marcador) esta en el servidor: PkBot.cs.
INSERT IGNORE INTO cq_npc (id, ownerid, playerid, name, type, lookface, idxserver, mapid, cellx, celly, datastr)
SELECT 60500, 0, 0, 'PkBotMaster', type, 50007, idxserver, mapid, 456, 395, datastr FROM cq_npc WHERE id = 455;
UPDATE cq_npc SET lookface = 50007, mapid = 1002, cellx = 456, celly = 395 WHERE id = 60500;

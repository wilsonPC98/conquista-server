-- Sala de practica PK contra bot: NPC "PkBotMaster" (id 60500) en Twin City (456,395), de frente al jugador.
-- type 2 = NPC de dialogo (TASK_NPC). La version anterior copiaba el type 1 (tienda) del NPC 455 y el cliente
-- abria una ventana Shop vacia ("Please select a shop first!") en vez del dialogo.
-- lookface 2927 = modelo 292 (enviado de PK de arena) mirando al SUR (7). Antes 50007 = WarriorGod.
-- Se puede repetir sin duplicar. La logica (dialogo, bot, marcador) esta en el servidor: PkBot.cs.
INSERT IGNORE INTO cq_npc (id, ownerid, playerid, name, type, lookface, idxserver, mapid, cellx, celly, datastr)
SELECT 60500, 0, 0, 'PkBotMaster', 2, 2927, idxserver, 1002, 456, 395, datastr FROM cq_npc WHERE id = 1209;
UPDATE cq_npc SET type = 2, lookface = 2927, mapid = 1002, cellx = 456, celly = 395 WHERE id = 60500;
-- Aspecto propio (cliente ini\npc.ini, NpcType1995): anciano a 135% con el aura 'carrdoor', mirando al frente (7).
UPDATE cq_npc SET lookface = 19957 WHERE id = 60500;
-- El aura ya la dibuja el propio NPC 60500 (efecto 'carrdoor' en npc.ini NpcType1995).
-- El NPC 60502 que se uso antes como aura sobra (mostraba un segundo nombre "Storekeeper"): se borra.
DELETE FROM cq_npc WHERE id = 60502;

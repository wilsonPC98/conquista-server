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
-- Aura sobre el NPC de entrada: NPC 60502 con aspecto 7600 (TeleportAura, la esfera azul) en la misma celda.
-- Al hacerle clic abre el mismo dialogo que PkBotMaster.
INSERT IGNORE INTO cq_npc (id, ownerid, playerid, name, type, lookface, idxserver, mapid, cellx, celly, datastr)
SELECT 60502, 0, 0, 'PkBotAura', 2, 7600, idxserver, 1002, 456, 395, datastr FROM cq_npc WHERE id = 1209;
UPDATE cq_npc SET type = 2, lookface = 7600, mapid = 1002, cellx = 456, celly = 395 WHERE id = 60502;
-- Aspecto propio (npc.ini NpcType1996): la base del TeleportAura SIN nombre (antes se cruzaban los nombres).
UPDATE cq_npc SET lookface = 19960 WHERE id = 60502;

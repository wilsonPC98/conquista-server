// World Conquer Online Project 2.5517 - Phoenix Project Based
// This project has been created by Felipe Vieira Vendramini
// Source Infrastructure based on Phoenix Source, written by Gareth Jensen
// This source is targeted to Conquer Online, client version 5517
// 
// Computer User: Felipe Vieira
// File Created by:  Felipe Vieira Vendramini 
// zfserver v2.5517 - MsgServer - 1004 - MsgTalk.cs
// Last Edit: 2016/11/24 11:02
// Created: 2016/11/24 11:02

using DB.Entities;
using DB.Repositories;
using MsgServer.Structures.Entities;
using MsgServer.Structures.Interfaces;
using MsgServer.Structures.Items;
using MsgServer.Structures.Society;
using MsgServer.Structures.World;
using ServerCore.Common;
using ServerCore.Common.Enums;
using ServerCore.Networking.Packets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MsgServer.Network.GameServer.Handlers
{
    /// <summary>
    /// This class encapsulates packet handlers for the server. Received packets are processed by the packet
    /// processing red-black tree structure in the packet handler class. The packet handler directs the packet
    /// to the correct packet handling function, found in this class.
    /// </summary>
    public static partial class Handlers
    {
        /// <summary>
        /// This function handles the chat message for a character. If the message has not been modified, the
        /// message will be processed and distributed to the rest of the server. If the message is a command,
        /// it will be processed by the server.
        /// </summary>
        /// <param name="pClient">The client being processed.</param>
        /// <param name="pMsg">The packet being processed.</param>
        public static void ProcessChatMessage(Client pClient, MsgTalk pMsg)
        {
            if (ServerCore.Utils.IsWindows)
            {
                // Error check the message to ensure it really is coming from the sender:
                if (pClient == null || !pClient.IsOnline())
                {
                    if (pClient != null)
                        pClient.Disconnect();
                    return;
                }
            }

            // The client prefixes chat text with a tab/space: strip it so commands are detected.
            if (pMsg.Message != null && pMsg.Message.TrimStart().StartsWith("/"))
                pMsg.Message = pMsg.Message.TrimStart();
            // Is the message being sent a command for the server?
            if (/*(pClient.Character.IsGm || pClient.Character.IsPm) && */pMsg.Message.StartsWith(@"/"))
            {
                PerformCommand(pClient, pMsg);
                if (pClient.Character.IsGm)
                    return;
            }
            // The message is not a command. Handle it by the channel sent on:
            // If the sender name contains GM or PM, store his message on the log.
            if (pClient.Character.IsGm || pClient.Character.IsPm)
            {
                ServerKernel.Log.GmLog("gm_chat", string.Format("[{0}] -> {1} to {2} -> {3}",
                    pMsg.Tone, pClient.Character.Name, pMsg.Recipient, pMsg.Message), true);
            }
            else if (pMsg.Recipient.Contains("[GM]") || pMsg.Recipient.Contains("[PM]"))// If someone tries to contact a GM or PM, store his message on the log.
            {
                ServerKernel.Log.GmLog("gm_chat", string.Format("[{0}] -> {1} to {2} -> {3}",
                    pMsg.Tone, pMsg.Sender, pMsg.Recipient, pMsg.Message), true);
            }

            if (pClient.Character.IsSilenced)
            {
                pClient.SendMessage(string.Format(ServerString.STR_SILENCED_FOR_A_WHILE, pClient.Character.SilenceRemaining));
                return;
            }

            switch (pMsg.Tone)
            {
                case ChatTone.TALK:
                    ProcessTalk(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_talk", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.GHOST:
                    ProcessGhost(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_ghost", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.WHISPER:
                    ProcessWhisper(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_whisper", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.TEAM:
                    ProcessTeam(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_team", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.GUILD:
                    ProcessGuild(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_syndicate", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.FRIEND:
                    ProcessFriend(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_friend", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.SERVICE:
                    ProcessSystem(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_service", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.FAMILY:
                    ProcessFamily(pClient, pMsg);
                    ServerKernel.Log.GmLog("chat_family", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                    break;
                case ChatTone.GUILD_ANNOUNCEMENT:
                    if (pClient.Character.Syndicate != null)
                    {
                        Syndicate syn = pClient.Character.Syndicate;
                        if (pClient.Character.SyndicateRank != SyndicateRank.GUILD_LEADER)
                            return;
                        syn.Announcement = pMsg.Message;
                        syn.Send(pMsg);
                    }
                    break;
                case ChatTone.VENDOR_HAWK:
                    {
                        if (pClient.Character.Booth != null && pClient.Character.Booth.Vending)
                        {
                            pClient.Character.Booth.HawkMessage = pMsg.Message;
                            pClient.Screen.Send(pMsg, false);
                            ServerKernel.Log.GmLog("chat_vendor", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                        }
                        break;
                    }
                case ChatTone.WORLD:
                {
                    ProcessWorld(pClient, pMsg);
                        ServerKernel.Log.GmLog("chat_world", string.Format("{0} speaks to {1}: {2}", pMsg.Sender, pMsg.Recipient, pMsg.Message));
                        break;
                }
                default:
                    ServerKernel.Log.SaveLog("Unhandled message type: " + pMsg.Tone, true, LogType.WARNING);
                    break;
            }
        }

        /// <summary>
        /// This function handles chat messages from the client for the talk channel. Speech from this channel is 
        /// distributed to the clients in the actor's screen.
        /// </summary>
        /// <param name="pClient">The client being processed.</param>
        /// <param name="pMsg">The message being processed.</param>
        private static void ProcessTalk(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null) return;
            pClient.Screen.Send(pMsg, false);
        }

        private static void ProcessGhost(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null) return;
            if (pClient.Character.IsAlive) return;

            List<IRole> around = pClient.Character.Screen.GetAroundPlayers;
            foreach (var player in around)
            {
                if (player.IsAlive && player.Profession/10 < 10 && player.Profession/10 != 6) continue;
                player.Send(pMsg);
            }
        }

        private static void ProcessWhisper(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null) return;

            var client = ServerKernel.Players.Values.FirstOrDefault(x => x.Character != null && x.Character.Name == pMsg.Recipient);
            if (client != null)
            {
                Character target = client.Character;
                if (target == null)
                {
                    pClient.SendMessage(ServerString.STR_TARGET_OFFLINE, ChatTone.TALK);
                    return;
                }

                pMsg.RecipientMesh = target.Lookface;
                pMsg.SenderMesh = pClient.Character.Lookface;
                target.Send(pMsg);
            }

            if (client == null)
            {
                pClient.SendMessage(ServerString.STR_TARGET_OFFLINE, ChatTone.TALK);
                return;
            }
        }

        private static void ProcessTeam(Client pClient, MsgTalk pMsg)
        {
            if (pClient.Character == null || pClient.Character.Team == null)
                return;
            pClient.Character.Team.Send(pMsg, pClient.Character.Identity);
        }

        private static void ProcessGuild(Client pClient, MsgTalk pMsg)
        {
            if (pClient.Character == null || pClient.Character.Syndicate == null)
                return;
            pClient.Character.Syndicate.Send(pMsg, pClient.Character.Identity);
        }

        private static void ProcessFriend(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null || pClient.Character.Friends.Count <= 0)
                return;

            foreach (var friend in pClient.Character.Friends.Values)
            {
                if (friend.IsOnline)
                    friend.User.Send(pMsg);
            }
        }

        private static void ProcessSystem(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null) return;

            int nAmount = 0;
            foreach (var target in ServerKernel.Players.Values.Where(x => x.Character.IsGm))
            {
                pMsg.Tone = ChatTone.WHISPER;
                pMsg.Recipient = target.Character.Name;
                ProcessWhisper(pClient, pMsg);
                nAmount++;
            }

            if (nAmount <= 0)
            {
                pClient.SendMessage(ServerString.STR_NO_GM_ONLINE, ChatTone.TIP);
                ServerKernel.Log.SaveLog(string.Format("Player({0}) left message to service: {1}", pClient.Character.Name, pMsg.Message), true, LogType.WARNING);
            }
        }

        private static void ProcessWorld(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null || !pClient.Character.IsAlive)
                return;

            if (!pClient.Character.IsWorldChatEnable)
            {
                //if (pClient.Character.Level < 70)
                //{
                //    return;
                //}
                return;
            }

            ServerKernel.SendMessageToAll(pMsg);
        }

        private static void ProcessFamily(Client pClient, MsgTalk pMsg)
        {
            if (pClient == null || pClient.Character == null || pClient.Character.Family == null)
                return;
            pClient.Character.Family.Send(pMsg, pClient.Character.Identity);
        }

        // PM commands: /ninja and /maxpro <trojan|warrior|archer|ninja|monk|water|fire>
        // Sets profession (master rank), level 140, stats, +12 set, skills and weapon proficiency.
        // Removes leftover set items (+12 / bless 7 / enchant 255) from the inventory.
        private static void ClearSetItems(Character pRole)
        {
            foreach (var it in pRole.Inventory.Items.Values.Where(x => x.Plus == 12 && x.ReduceDamage == 7 && x.Enchantment == 255).ToList())
                pRole.Inventory.Remove(it.Identity);
        }

        // equip=false: only puts the class set (+12) in the inventory, without changing anything else.
        private static void MaxClass(Character pRole, string cls, bool equip = true)
        {
            ushort prof; ushort str, agi, vit, spi;
            uint head, neck, armor, right, left, ring, boots;
            ushort[] weaponSkills;
            ushort[][] magics; // {type, level}

            switch ((cls ?? "").ToLower())
            {
                case "trojan":
                    prof = 15; str = 300; agi = 300; vit = 500; spi = 0;
                    head = 118309; neck = 120269; armor = 130309; right = 410439; left = 410439; ring = 150269; boots = 160249; // trojan: doble arma
                    weaponSkills = new ushort[] { 410, 480 };
                    magics = new[] { new ushort[] { 1110, 0 }, new ushort[] { 1115, 4 }, new ushort[] { 1190, 2 } };
                    break;
                case "warrior":
                    prof = 25; str = 300; agi = 300; vit = 500; spi = 0;
                    head = 111309; neck = 120269; armor = 131309; right = 561439; left = 900309; ring = 150269; boots = 160249;
                    weaponSkills = new ushort[] { 561 };
                    magics = new[] { new ushort[] { 1015, 0 }, new ushort[] { 1020, 0 }, new ushort[] { 1025, 0 }, new ushort[] { 1040, 0 },
                        new ushort[] { 1045, 4 }, new ushort[] { 1046, 4 }, new ushort[] { 1051, 0 }, new ushort[] { 1320, 2 },
                        new ushort[] { 10311, 0 } }; // 10311 Perseverance: escudo + arma a dos manos
                    break;
                case "archer":
                    prof = 45; str = 100; agi = 1000; vit = 500; spi = 0;
                    head = 113309; neck = 120269; armor = 133309; right = 500429; left = 1050002; ring = 150269; boots = 160249;
                    weaponSkills = new ushort[] { 500 };
                    magics = new[] { new ushort[] { 8000, 5 }, new ushort[] { 8001, 5 }, new ushort[] { 8002, 0 }, new ushort[] { 9000, 3 } };
                    break;
                case "ninja":
                    prof = 55; str = 100; agi = 1000; vit = 500; spi = 0;
                    head = 112309; neck = 120269; armor = 135309; right = 601439; left = 601439; ring = 150269; boots = 160249;
                    weaponSkills = new ushort[] { 601 };
                    magics = new[] { new ushort[] { 6000, 4 }, new ushort[] { 6001, 4 }, new ushort[] { 6002, 4 }, new ushort[] { 6003, 4 },
                        new ushort[] { 6004, 0 }, new ushort[] { 6010, 0 }, new ushort[] { 6011, 0 } };
                    break;
                case "monk":
                    prof = 65; str = 100; agi = 300; vit = 500; spi = 0;
                    head = 143309; neck = 120269; armor = 136309; right = 610439; left = 0; ring = 151269; boots = 160249;
                    weaponSkills = new ushort[] { 610 };
                    magics = new[] { new ushort[] { 10390, 0 }, new ushort[] { 10400, 0 }, new ushort[] { 10425, 0 }, new ushort[] { 10430, 0 },
                        new ushort[] { 10395, 4 }, new ushort[] { 10410, 4 }, new ushort[] { 10415, 4 }, new ushort[] { 10420, 4 },
                        new ushort[] { 10421, 4 }, new ushort[] { 10422, 4 }, new ushort[] { 10423, 4 }, new ushort[] { 10424, 4 },
                        new ushort[] { 10381, 4 }, new ushort[] { 10490, 4 } };
                    break;
                case "water":
                case "taoist":
                    prof = 135; str = 0; agi = 300; vit = 500; spi = 1000;
                    head = 114309; neck = 121269; armor = 134309; right = 421439; left = 0; ring = 152279; boots = 160249;
                    weaponSkills = new ushort[] { 421 };
                    magics = new[] { new ushort[] { 1000, 4 }, new ushort[] { 1005, 4 }, new ushort[] { 1050, 0 }, new ushort[] { 1055, 4 },
                        new ushort[] { 1075, 4 }, new ushort[] { 1085, 4 }, new ushort[] { 1090, 4 }, new ushort[] { 1095, 4 },
                        new ushort[] { 1100, 0 }, new ushort[] { 1170, 4 }, new ushort[] { 1175, 4 }, new ushort[] { 1190, 2 },
                        new ushort[] { 1195, 2 }, new ushort[] { 3090, 5 } };
                    break;
                case "fire":
                    prof = 145; str = 0; agi = 300; vit = 500; spi = 1000;
                    head = 114309; neck = 121269; armor = 134309; right = 421439; left = 0; ring = 152279; boots = 160249;
                    weaponSkills = new ushort[] { 421 };
                    magics = new[] { new ushort[] { 1000, 4 }, new ushort[] { 1005, 4 }, new ushort[] { 1050, 0 }, new ushort[] { 1075, 4 },
                        new ushort[] { 1085, 4 }, new ushort[] { 1090, 4 }, new ushort[] { 1095, 4 }, new ushort[] { 1100, 0 },
                        new ushort[] { 1170, 4 }, new ushort[] { 1175, 4 }, new ushort[] { 1190, 2 }, new ushort[] { 1195, 2 },
                        new ushort[] { 3090, 5 }, new ushort[] { 1001, 3 }, new ushort[] { 1002, 3 }, new ushort[] { 1010, 0 },
                        new ushort[] { 1120, 3 }, new ushort[] { 1125, 0 }, new ushort[] { 1150, 7 }, new ushort[] { 1160, 3 },
                        new ushort[] { 1165, 3 }, new ushort[] { 1180, 7 }, new ushort[] { 5001, 0 } };
                    break;
                default:
                    pRole.Send("PM> Use: /maxpro trojan|warrior|archer|ninja|monk|water|fire", ChatTone.TOP_LEFT);
                    return;
            }

            if (equip)
            {
                pRole.Profession = prof;
                pRole.Level = ServerKernel.MAX_UPLEVEL;
                pRole.Experience = 0;
                pRole.Strength = str;
                pRole.Agility = agi;
                pRole.Vitality = vit;
                pRole.Spirit = spi;
                pRole.AdditionalPoints = 0;
                pRole.Silver = 2000000000;
                pRole.ChangeEmoney(1000000, true);
            }

            // Skills first: weapons require their weapon proficiency to be equipped.
            if (equip)
            {
                foreach (var m in magics)
                {
                    if (!pRole.Magics.Magics.ContainsKey(m[0]))
                        pRole.Magics.Create(m[0], (byte)m[1]);
                }
                foreach (ushort ws in weaponSkills)
                {
                    pRole.WeaponSkill.EnsureLevel(ws, 20);
                }
            }

            // Remove (delete) whatever is equipped in the slots we are going to fill.
            if (equip)
            {
                // LEFT_HAND primero: al quitar la mano derecha el servidor manda la izquierda a la bolsa.
                foreach (ItemPosition pos in new[] { ItemPosition.LEFT_HAND, ItemPosition.RIGHT_HAND, ItemPosition.HEADWEAR,
                    ItemPosition.NECKLACE, ItemPosition.ARMOR, ItemPosition.RING, ItemPosition.BOOTS })
                    pRole.Equipment.Remove(pos, Equipment.ItemRemoveMethod.DELETE);
                ClearSetItems(pRole); // borra tambien lo que haya quedado en la bolsa
            }

            // type, position
            uint[][] gear =
            {
                new uint[] { head, 1 }, new uint[] { neck, 2 }, new uint[] { armor, 3 },
                new uint[] { right, 4 }, new uint[] { left, 5 }, new uint[] { ring, 6 }, new uint[] { boots, 8 }
            };

            int equipped = 0, total = 0;
            string failed = "";
            foreach (var g in gear)
            {
                if (g[0] == 0) continue;
                total++;
                DbItemtype info;
                if (!ServerKernel.Itemtype.TryGetValue(g[0], out info))
                {
                    failed += " " + g[0] + "(no existe)";
                    continue;
                }
                bool isArrow = g[0] / 1000 == 1050;
                var db = new DbItem
                {
                    Type = g[0],
                    PlayerId = pRole.Identity,
                    Amount = info.AmountLimit,
                    AmountLimit = info.AmountLimit,
                    Gem1 = (byte)(isArrow ? 0 : 13),
                    Gem2 = (byte)(isArrow ? 0 : 13),
                    Magic3 = (byte)(isArrow ? 0 : 12),
                    ReduceDmg = (byte)(isArrow ? 0 : 7),
                    AddLife = (byte)(isArrow ? 0 : 255),
                    Color = 3,
                    StackAmount = 1,
                    Position = 0
                };
                var item = new Item(pRole, db);
                item.Save();
                if (!pRole.Inventory.Add(item))
                    continue;
                if (!equip)
                {
                    equipped++; // left in the inventory
                    continue;
                }
                if (pRole.Equipment.Add(item.Identity, (byte)g[1]))
                    equipped++;
                else
                {
                    failed += " " + info.Name;
                    pRole.Inventory.Remove(item.Identity); // could not equip: do not leave it in the bag
                }
            }

            if (!equip)
            {
                pRole.Send(string.Format("PM> {0} set: {1}/{2} items in your bag.", cls, equipped, total), ChatTone.TOP_LEFT);
                return;
            }
            pRole.Equipment.SendEquipedItems();
            pRole.RecalculateAttributes();
            pRole.Life = pRole.MaxLife;
            pRole.Mana = pRole.MaxMana;
            pRole.Save();
            pRole.Send(string.Format("PM> {0} Lv{1}: {2}/{3} items equipped.{4}", cls, pRole.Level, equipped, total,
                failed.Length > 0 ? " FAILED:" + failed : ""), ChatTone.TOP_LEFT);
        }

        // /maxall: extras al maximo para el personaje actual (garment, talismanes +12, montura +12,
        // fusta, armadura de montura, botella, VIP 6, todas las subclases 9/9 y halos de top).
        private static Item CreateMaxItem(Character pRole, uint type, byte gem1, byte gem2, byte plus, byte bless, byte enchant)
        {
            DbItemtype info;
            if (!ServerKernel.Itemtype.TryGetValue(type, out info))
                return null;
            var db = new DbItem
            {
                Type = type,
                PlayerId = pRole.Identity,
                Amount = info.AmountLimit,
                AmountLimit = info.AmountLimit,
                Gem1 = gem1,
                Gem2 = gem2,
                Magic3 = plus,
                ReduceDmg = bless,
                AddLife = enchant,
                Color = 3,
                StackAmount = 1,
                Position = 0
            };
            var item = new Item(pRole, db);
            item.Save();
            if (!pRole.Inventory.Add(item))
                return null;
            return item;
        }

        private static void MaxExtras(Character pRole)
        {
            string ok = "", failed = "";

            // type, posicion, gema1, gema2, plus, bless, enchant
            uint[][] extras =
            {
                new uint[] { 187405, (uint) ItemPosition.GARMENT, 0, 0, 0, 0, 0 },            // ArmorofHolyLight
                new uint[] { 201009, (uint) ItemPosition.ATTACK_TALISMAN, 103, 103, 12, 0, 0 }, // HeavenFan +12 (2 SuperThunder)
                new uint[] { 202009, (uint) ItemPosition.DEFENCE_TALISMAN, 123, 123, 12, 0, 0 },// StarTower +12 (2 SuperGlory)
                new uint[] { 300000, (uint) ItemPosition.STEED, 0, 0, 12, 0, 0 },              // Steed +12
                new uint[] { 200009, (uint) ItemPosition.STEED_ARMOR, 0, 0, 0, 0, 0 },         // GoldenTiger (armadura de montura)
                new uint[] { 203009, (uint) ItemPosition.CROP, 0, 0, 12, 0, 0 },               // RidingCrop +12
                new uint[] { 2100245, (uint) ItemPosition.BOTTLE, 0, 0, 0, 0, 0 }              // HolyPhoenixCup
            };

            foreach (var e in extras)
            {
                var pos = (ItemPosition) e[1];
                Item old;
                if (pRole.Equipment.Items.TryGetValue(pos, out old))
                    pRole.Equipment.Remove(pos, Equipment.ItemRemoveMethod.DELETE); // no se guarda en la bolsa

                Item item = CreateMaxItem(pRole, e[0], (byte) e[2], (byte) e[3], (byte) e[4], (byte) e[5], (byte) e[6]);
                if (item == null)
                {
                    failed += " " + e[0];
                    continue;
                }
                if (pRole.Equipment.Add(item.Identity, (byte) e[1]))
                    ok += " " + item.Itemtype.Name;
                else
                {
                    failed += " " + item.Itemtype.Name;
                    pRole.Inventory.Remove(item.Identity);
                }
            }

            // Segunda reencarnacion (+10 de Battle Power)
            if (pRole.Metempsychosis < 2)
                pRole.Metempsychosis = 2;

            // VIP 6 (se guarda en la cuenta)
            try
            {
                pRole.Owner.VipLevel = 6;
                var repo = new AccountRepository();
                DbAccount acc = repo.SearchByIdentity(pRole.Owner.AccountIdentity);
                if (acc != null)
                {
                    acc.Vip = 6;
                    repo.SaveOrUpdate(acc);
                }
                pRole.UpdateClient(ClientUpdateType.VIP_LEVEL, (byte) 6, false);
                pRole.Send(new MsgVipFunctionValidNotify());
            }
            catch (Exception ex)
            {
                failed += " VIP(" + ex.Message + ")";
            }

            // Subclases: todas aprendidas, nivel 9 y fase 9
            foreach (SubClasses sc in new[] { SubClasses.MARTIAL_ARTIST, SubClasses.WARLOCK, SubClasses.CHI_MASTER,
                SubClasses.SAGE, SubClasses.APOTHECARY, SubClasses.PERFORMER, SubClasses.WRANGLER })
            {
                if (!pRole.SubClass.Professions.ContainsKey(sc))
                    pRole.SubClass.Create(sc);
                ISubclass sub;
                if (pRole.SubClass.Professions.TryGetValue(sc, out sub))
                {
                    sub.Level = 9;
                    sub.Promotion = 9;
                    pRole.SubClass.Save(sub);
                }
            }
            pRole.SubClass.SendAll();
            pRole.SubClass.LearnAll();

            // Halos de top (1 dia): clase del personaje + top guild + PK mensual
            int classHalo = 0;
            switch (pRole.Profession / 10)
            {
                case 1: classHalo = Core.Common.Enums.FlagInt.TOP_TRO; break;
                case 2: classHalo = Core.Common.Enums.FlagInt.TOP_WARRIOR; break;
                case 4: classHalo = Core.Common.Enums.FlagInt.TOP_ARCHER; break;
                case 5: classHalo = Core.Common.Enums.FlagInt.TOP_NINJA; break;
                case 13: classHalo = Core.Common.Enums.FlagInt.TOP_WATER; break;
                case 14: classHalo = Core.Common.Enums.FlagInt.TOP_FIRE; break;
            }
            const int HALO_SECS = 86400;
            if (classHalo != 0)
                pRole.AttachStatus(pRole, classHalo, 0, HALO_SECS, 0, 0, pRole.Identity);
            pRole.AttachStatus(pRole, Core.Common.Enums.FlagInt.TOP_GUILD, 0, HALO_SECS, 0, 0, pRole.Identity);
            pRole.AttachStatus(pRole, Core.Common.Enums.FlagInt.MONTH_PK, 0, HALO_SECS, 0, 0, pRole.Identity);

            pRole.Equipment.SendEquipedItems();
            pRole.RecalculateAttributes();
            pRole.Life = pRole.MaxLife;
            pRole.Mana = pRole.MaxMana;
            pRole.Save();
            pRole.Send("PM> maxall OK:" + ok + " | VIP 6 | subclases 9/9 | halos" +
                (failed.Length > 0 ? " | FAILED:" + failed : ""), ChatTone.TOP_LEFT);
        }

        public static void PerformCommand(Client pClient, MsgTalk pMsg)
        {
            try
            {
                ServerKernel.Log.GmLog("gm_command", string.Format("{0} => {1}", pClient.Character.Name, pMsg.Message));

                string[] command = pMsg.Message.Split(new[] { ' ' }, 3); // Limited to 3. Not change this or the commands not working correctly.
                string[] commandFullParameters = pMsg.Message.Split(' '); // Use this for working with all parameters

                if (command.Length <= 0) return;
                Character pRole = pClient.Character;

                if (pRole.IsPm)
                {
                    switch (command[0])
                    {
                        #region Test War NPC
                        case "/testwarnpc":
                            {
                                Random temp = new Random();
                                int x = 0;
                                int y = 0;
                                for (int i = 52; i < 60; i++)
                                {
                                    MsgNpcInfoEx pBuffer = new MsgNpcInfoEx
                                    {
                                        Identity = (uint)(temp.Next(400000, 500000)),
                                    };
                                    pBuffer.Lookface = 8686;
                                    pBuffer.Life = 20000000;
                                    pBuffer.MaxLife = 20000000;
                                    pBuffer.MapX = (ushort)(pClient.Character.MapX - 9 + (x += 3));
                                    if (x > 6) { y++; x = 0; }
                                    pBuffer.MapY = (ushort)(pClient.Character.MapY - 9 + (y += 3));
                                    pBuffer.Flag = (ushort)i;
                                    pBuffer.Type = 17;
                                    pBuffer.Name = "Flag"+i;
                                    Console.WriteLine("{0} {1} {2}:{3} Offset: {4}", pBuffer.Identity, pBuffer.Name, pBuffer.MapX, pBuffer.MapY, i);
                                    pClient.Send(pBuffer);
                                }
                                pClient.Send(new MsgTalk(string.Format("Initial pos: {0}:{1}", pClient.Character.MapX, pClient.Character.MapY), ChatTone.TALK));
                                break;
                            }
                        #endregion
                        #region Attach Status
                        case "/attachstatus":
                            {
                                // Numero = el de ini/statuseffect.ini del cliente (bit N). El servidor usa N+1.
                                // /attachstatus <numero> [segundos]   (por defecto 3600 = 1 hora)
                                if (command.Length < 2) return;
                                string[] ap = command[1].Trim().Split(' ');
                                int status = int.Parse(ap[0]) + 1;
                                int secs = 3600;
                                if (command.Length > 2) int.TryParse(command[2].Trim(), out secs);
                                else if (ap.Length > 1) int.TryParse(ap[1], out secs);
                                pRole.DetachStatus(status);
                                bool okStatus = pRole.AttachStatus(pRole, status, 0, secs, 0, 0, pRole.Identity);
                                pRole.Send(string.Format("PM> attachstatus {0} ({1}s): {2}", ap[0], secs, okStatus ? "OK" : "FAILED"), ChatTone.TOP_LEFT);
                                break;
                            }
                        case "/detachstatus":
                            {
                                if (command.Length < 2) return;
                                pRole.DetachStatus(int.Parse(command[1].Trim()) + 1);
                                break;
                            }
                        #endregion
                        #region Test Spawn Packet
                        case "/spawnpacket":
                            {
                                //List<uint[]> flowerCharms = new List<uint[]>(4);
                                //uint[] roses =
                                //{
                                //    30010002, 30010002, 30020002, 30030002, 30040002, 30100002, 30110002, 30300002,
                                //    30010001, 30010001, 30020001, 30030001, 30040001, 30100001, 30110001, 30300001
                                //};
                                //uint[] white =
                                //{
                                //    30010102, 30010102, 30020102, 30030102, 30040102, 30100102, 30110102, 30300102,
                                //    30010101, 30010101, 30020101, 30030101, 30040101, 30100101, 30110101, 30300101
                                //};
                                //uint[] orchids =
                                //{
                                //    30010202, 30010202, 30020202, 30030202, 30040202, 30100202, 30110202, 30300202, 
                                //    30010201, 30010201, 30020201, 30030201, 30040201, 30100201, 30110201, 30300201
                                //};
                                //uint[] tulips =
                                //{
                                //    30010302, 30010302, 30020302, 30030302, 30040302, 30100302, 30110302, 30300302, 
                                //    30010301, 30010301, 30020301, 30030301, 30040301, 30100301, 30110301, 30300301
                                //};
                                //flowerCharms.Add(roses);
                                //flowerCharms.Add(white);
                                //flowerCharms.Add(orchids);
                                //flowerCharms.Add(tulips);

                                Random temp = new Random();

                                //for (int i = 0; i < 4; i++)
                                //{
                                //    for (int j = 0; j < 16; j++)
                                //    {
                                //        CharacterSpawn pBuffer = new CharacterSpawn((uint)(temp.Next(1100000, 2000000)));
                                //        pBuffer.Action = EntityAction.SIT;
                                //        pBuffer.Armor = 135109;
                                //        pBuffer.ArmorColor = 2;
                                //        pBuffer.Helmet = 113109;
                                //        pBuffer.HelmetColor = 2;
                                //        pBuffer.Garment = 181355;
                                //        pBuffer.Direction = FacingDirection.SOUTH_WEST;
                                //        pBuffer.GuildIdentity = 100;
                                //        pBuffer.GuildRank = SyndicateRank.GUILD_LEADER;
                                //        pBuffer.Mesh = 1031003;
                                //        pBuffer.Metempsychosis = 2;
                                //        pBuffer.FlowerRankingDict = flowerCharms[i][j];
                                //        pBuffer.Nobility = 12;
                                //        pBuffer.QuizPoints = 1500;
                                //        pBuffer.MapX = (ushort)(pClient.Character.MapX + i * 2);
                                //        pBuffer.MapY = (ushort)(pClient.Character.MapY + j);
                                //        pBuffer.Life = 10000;
                                //        pBuffer.Level = 130;
                                //        pBuffer.LeftHand = 601339;
                                //        pBuffer.RightHand = 601339;
                                //        pBuffer.StringCount = 1;
                                //        pBuffer.Name = string.Format("Test{0}-{1}[PM]", i, j);

                                //        pClient.Send(pBuffer);
                                //    }
                                //}

                                //MsgPlayer pBuffer = new MsgPlayer((uint)(900000 + pRole.MapX * 100 + pRole.MapY));
                                ////pBuffer.Action = EntityAction.SIT;
                                ////pBuffer.Armor = 0;
                                ////pBuffer.ArmorColor = 2;
                                ////pBuffer.Helmet = 0;
                                ////pBuffer.HelmetColor = 0;
                                ////pBuffer.Hairstyle = 200;
                                ////pBuffer.Garment = 0;
                                ////pBuffer.Direction = FacingDirection.SOUTH_WEST;
                                ////pBuffer.GuildIdentity = 80;
                                ////pBuffer.GuildRank = SyndicateRank.MANAGER;
                                //pBuffer.Mesh = 513;
                                ////pBuffer.Metempsychosis = 2;
                                ////pBuffer.Nobility = 9;
                                ////pBuffer.QuizPoints = 50000;
                                ////pBuffer.MapX = pClient.Character.MapX;
                                ////pBuffer.MapY = pClient.Character.MapY;
                                ////pBuffer.WriteUInt(3000000000, 80);
                                ////pBuffer.Life = 10000;
                                ////pBuffer.MonsterLevel = 250;
                                ////pBuffer.LeftHand = 0;
                                ////pBuffer.FlowerRanking = 30020302;
                                ////pBuffer.RightHand = 0;
                                //pBuffer.MapX = pRole.MapX;
                                //pBuffer.MapY = pRole.MapY;
                                //pBuffer.Level = pBuffer.MonsterLevel = 1;
                                //pBuffer.StringCount = 1;
                                //pBuffer.Name = string.Format("CTFlag", 0, 0);
                                ////pBuffer.SecondName = "312321312";
                                ////pBuffer.FamilyName = "Testando4";
                                //pBuffer.FamilyIdentity = 3;
                                //pBuffer.FamilyRank = FamilyRank.CLAN_LEADER;

                                //int x = 0;
                                //int y = 0;
                                //for (int i = 0; i < 4; i++)
                                //{
                                //    MsgPlayer pBuffer = new MsgPlayer((uint)(temp.Next(1000000, 2000000)));
                                //    //pBuffer.Action = EntityAction.DANCE7;
                                //    pBuffer.Armor = 130109;
                                //    pBuffer.ArmorColor = 5;
                                //    pBuffer.Helmet = 113109;
                                //    pBuffer.HelmetColor = 6;
                                //    //pBuffer.Flag1 = 1UL << 50;
                                //    //pBuffer.WriteByte(6, 109);
                                //    pBuffer.Hairstyle = 0;
                                //    pBuffer.Garment = 187465;
                                //    pBuffer.Direction = FacingDirection.SOUTH_EAST;
                                //    pBuffer.GuildIdentity = 100;
                                //    pBuffer.GuildRank = SyndicateRank.GUILD_LEADER;
                                //    pBuffer.Mesh = 1003;
                                //    pBuffer.Metempsychosis = 2;
                                //    pBuffer.Nobility = 12;
                                //    pBuffer.QuizPoints = 1500;
                                //    //pBuffer.MonsterLevel = 140;
                                //    //pBuffer.WriteUInt(140, 82);
                                //    //pBuffer.WriteUShort(10000, 80);
                                //    //pBuffer.Life = 10000;
                                //    //pBuffer.WriteByte(1, 181);
                                //    pBuffer.MapX = (ushort)(pClient.Character.MapX - 9 + x++ + x++);
                                //    if (x > 6) { y++; x = 0; }
                                //    pBuffer.MapY = (ushort)(pClient.Character.MapY - 9 + y);
                                //    //pBuffer.Life = 10000;
                                //    pBuffer.Level = 140;
                                //    pBuffer.LeftHand = 900108;
                                //    pBuffer.FlowerRanking = 30020302;
                                //    pBuffer.RightHand = 410058;
                                //    pBuffer.RightHandArtifact = 800110;
                                //    pBuffer.LeftHandArtifact = 800415;
                                //    pBuffer.ArmorArtifact = 822053;
                                //    pBuffer.WriteUInt((uint) i, 38);
                                //    //pBuffer.WriteUInt(100, i + 4);
                                //    pBuffer.StringCount = 1;
                                //    pBuffer.Name = string.Format("User[{0},{1}]", pBuffer.MapX, pBuffer.MapY);
                                //    //pBuffer.FamilyIdentity = 2;
                                //    //pBuffer.FamilyRank = FamilyRank.CLAN_LEADER;
                                //    //pBuffer.SecondName = "Second";
                                //    //pBuffer.FamilyName = "FamilyName";
                                //    Console.WriteLine("{0} {1} {2}:{3} Offset: {4}", pBuffer.Identity, pBuffer.Name, pBuffer.MapX, pBuffer.MapY, i);
                                //    pClient.Send(pBuffer);
                                //}
                                //pClient.Send(new MsgTalk(string.Format("Initial pos: {0}:{1}", pClient.Character.MapX, pClient.Character.MapY), ChatTone.TALK));

                                //MsgNpcInfo pBuffer = new MsgNpcInfo
                                //{
                                //    Identity = (uint)(900000+pRole.MapX*100+pRole.MapY),
                                //    Lookface = 531,
                                //    MapX = pRole.MapX,
                                //    MapY = pRole.MapY,
                                //    Sort = 0,
                                //    Kind = 0
                                //};
                                //pClient.Send(pBuffer);

                                return;
                            }
                        #endregion
                        #region Test Nobility Icon
                        case "/sendnobility":
                            {
                                string nobilityInfoString = string.Format("{0} {1} {2:d} {3}", pClient.Identity, 0, 0, -1);
                                var nPacket = new MsgPeerage(42 + nobilityInfoString.Length);
                                nPacket.WriteByte(1, 29);
                                nPacket.WriteStringWithLength(nobilityInfoString, 30);
                                nPacket.Action = NobilityAction.INFO;
                                nPacket.DataLow = pClient.Identity;
                                pClient.Send(nPacket);
                                return;
                            }
                        #endregion
                        #region Test Quiz Show Packet
                        case "/quizbuff":
                            {
                                var msg = new MsgQuiz()
                                {
                                    TimePerQuestion = 30,
                                    Type = QuizShowType.START_QUIZ
                                };
                                pRole.Send(msg);
                                msg = new MsgQuiz
                                {
                                    Type = QuizShowType.QUESTION_QUIZ,
                                    LastCorrectAnswer = 0,
                                    QuestionNumber = 1,
                                    TimeTaken = 10,
                                    ExperienceAwarded = 20,
                                    CurrentScore = 30
                                };
                                msg.WriteUShort(15, 16);
                                msg.AddString("Quem~tem~a~maior~rola~do~conquer?", "Rodrigo", "Teles", "Teles", "Rodrigo");
                                pRole.Send(msg);

                                break;
                            }
                        #endregion
                        #region Test Flower Packets
                        case "/test1150":
                            {
                                MsgFlower msg = new MsgFlower
                                {
                                    Identity = pRole.Identity,
                                    Mode = 1,
                                };
                                msg.WriteUInt(2, 16);
                                msg.WriteUInt(1, 17);
                                pRole.Send(msg);
                                break;
                            }
                        case "/test1151":
                            {
                                MsgRank msg = new MsgRank
                                {
                                    FlowerIdentity = pRole.Identity,
                                    Mode = 1
                                };
                                msg.WriteUInt(2, 12);
                                pRole.Send(msg);
                                break;
                            }
                        #endregion
                        #region Test Data Packet
                        case "/msggeneral":
                            {
                                string[] fullComm = pMsg.Message.Split(' ');
                                if (fullComm.Length < 4)
                                    return;

                                GeneralActionType genAct = (GeneralActionType)ushort.Parse(fullComm[1]);
                                uint identity = fullComm[2] == "self" ? pClient.Character.Identity : uint.Parse(fullComm[2]);
                                uint data = uint.Parse(fullComm[3]);
                                if (fullComm.Length == 4)
                                {
                                    pRole.Send(new MsgAction(identity, data, pClient.Character.MapX, pClient.Character.MapY,
                                        genAct));
                                }
                                else
                                {
                                    uint data2 = uint.Parse(fullComm[4]);
                                    var msg = new MsgAction(identity, data, pClient.Character.MapX, pClient.Character.MapY,
                                        genAct)
                                    {
                                        Details = data2
                                    };
                                    msg.WriteUInt(data, 20);
                                    pRole.Send(msg);
                                }
                                return;
                            }
                        #endregion
                        #region AddNPC
                        case "/addnpc":
                            {
                                if (commandFullParameters.Length >= 4)
                                {
                                    uint.TryParse(commandFullParameters[1], out uint NpcId);
                                    string NpcName = commandFullParameters[2];
                                    ushort.TryParse(commandFullParameters[3], out ushort NpcType);
                                    ushort.TryParse(commandFullParameters[4], out ushort NpcLookface);
                                    bool.TryParse(commandFullParameters[5], out bool NpcTemporal);

                                    DbNpc npc = new DbNpc
                                    {
                                        Id = NpcId,
                                        Name = commandFullParameters[2],
                                        Mapid = pRole.Map.Identity,
                                        Cellx = pRole.MapX,
                                        Celly = pRole.MapY,
                                        Type = NpcType,
                                        Lookface = NpcLookface,

                                    };
                                    GameNpc gameNPC = new GameNpc(npc);

                                    if (pRole.Map.GameObjects.TryAdd(gameNPC.Identity, gameNPC))
                                    {
                                        if (NpcTemporal)
                                        {
                                            pRole.Send("NPC Added (Temporal)");
                                        }
                                        else
                                        {
                                            pRole.Send("NPC Added (Temporal)");
                                            //if (gameNPC.Save())
                                            //{
                                            //    pRole.Send("NPC Added and saved in Database");
                                            //}
                                            //else
                                            //{
                                            //    pRole.Send("NPC Added. Cannot be added in Database due a error.");
                                            //}
                                        }
                                    }
                                    else
                                    {
                                        pRole.Send("NPC Cannot added. Error");
                                    }
                                } else
                                {
                                    pRole.Send("Command need parameters: /addnpc id name type lookface temporal(true/false)");
                                }
                                break;
                            }
                        #endregion
                        #region Msg Item
                        case "/msgitem":
                            {
                                if (command.Length < 3)
                                    return;

                                ItemAction pAct = (ItemAction)uint.Parse(command[1]);
                                uint idItem = uint.Parse(command[2]);

                                MsgMapItem msg = new MsgMapItem
                                {
                                    Identity = (uint)pClient.Character.Map.FloorItem,
                                    DropType = 4,
                                    ItemColor = 3,
                                    Itemtype = 410339,
                                    MapX = (ushort)(pClient.Character.MapX + 2),
                                    MapY = (ushort)(pClient.Character.MapY + 1)
                                };
                                pClient.Send(msg);
                                return;
                            }
                        #endregion
                        #region Uplev
                        case "/uplev":
                            {
                                if (command.Length < 2)
                                    return;

                                pClient.Character.AwardLevel(ushort.Parse(command[1]));
                                break;
                            }
                        #endregion
                        #region Level
                        case "/level":
                            {
                                if (command.Length < 2)
                                    return;

                                pClient.Character.SetLevel(ushort.Parse(command[1]));
                                break;
                            }
                        #endregion
                        #region AwardMoney
                        case "/awardmoney":
                        case "/money":
                            {
                                if (command.Length < 2)
                                    return;
                                long parse = long.Parse(command[1]);
                                if (parse < 0)
                                    parse *= -1;
                                pClient.Character.ChangeMoney(parse);
                                break;
                            }
                        #endregion
                        #region Emoney/Cps
                        case "/emoney":
                            {
                                if (command.Length < 2)
                                    return;
                                long parse = long.Parse(command[1]);
                                if (parse < 0)
                                    parse *= -1;
                                pClient.Character.ChangeEmoney(parse);
                                break;
                            }
                        case "/cps":
                            {
                                if (command.Length < 2)
                                    return;
                                long parse = long.Parse(command[1]);
                                if (parse < 0)
                                    parse *= -1;
                                pClient.Character.ChangeEmoney(parse, true);
                                break;
                            }
                        #endregion
                        #region Superman
                        case "/superman":
                            {
                                // Add Strength
                                if ((pClient.Character.Strength + 500) > ushort.MaxValue)
                                    pClient.Character.ChangeForce((ushort)(ushort.MaxValue - pClient.Character.Strength));
                                else
                                    pClient.Character.ChangeForce(500);
                                // Add Agility
                                if ((pClient.Character.Agility + 500) > ushort.MaxValue)
                                    pClient.Character.ChangeSpeed((ushort)(ushort.MaxValue - pClient.Character.Agility));
                                else
                                    pClient.Character.ChangeSpeed(500);
                                //Add Vitality
                                if ((pClient.Character.Vitality + 500) > ushort.MaxValue)
                                    pClient.Character.ChangeHealth((ushort)(ushort.MaxValue - pClient.Character.Vitality));
                                else
                                    pClient.Character.ChangeHealth(500);
                                // Add Spirit
                                if ((pClient.Character.Spirit + 500) > ushort.MaxValue)
                                    pClient.Character.ChangeSoul((ushort)(ushort.MaxValue - pClient.Character.Spirit));
                                else
                                    pClient.Character.ChangeSoul(500);
                                break;
                            }
                        #endregion
                        #region Award Item
                        case "/awarditem":
                            {
                                if (command.Length < 2)
                                    return;

                                if (command.Length == 2)
                                {
                                    if (pClient.Character.Inventory.Create(uint.Parse(command[1])))
                                        pClient.Send(new MsgTalk("PM> Item created.", ChatTone.TOP_LEFT, Color.Yellow));
                                    else
                                        pClient.Send(new MsgTalk("PM> Failed to create item. " + command[1], ChatTone.TOP_LEFT, Color.Yellow));
                                }
                                break;
                            }
                        #endregion
                        #region Award Item (By Name And Quality)
                        case "/item":
                            {
                                if (command.Length < 2)
                                    return;

                                if (command.Length >= 2)
                                {
                                    KeyValuePair<uint, DbItemtype> dbItemKVP = ServerKernel.Itemtype.Where(x => x.Value.Name == command[1]).FirstOrDefault();
                                    if (command.Length == 3)
                                    {
                                        dbItemKVP = ServerKernel.Itemtype.Where(x => x.Value.Name == command[1] && x.Value.Type.ToString()[x.Value.Type.ToString().Length-1] == uint.Parse(command[2])).FirstOrDefault();
                                    }
                                    if (dbItemKVP.Key != 0)
                                    {
                                        DbItemtype dbItem = dbItemKVP.Value;
                                        if (pClient.Character.Inventory.Create(dbItem.Type))
                                        {
                                            pClient.Send(new MsgTalk("PM> Item created.", ChatTone.TOP_LEFT, Color.Yellow));
                                        } else
                                        {
                                            pClient.Send(new MsgTalk("PM> Failed to create item. " + command[1], ChatTone.TOP_LEFT, Color.Yellow));
                                        }
                                    } else
                                    {
                                        pClient.Send(new MsgTalk("PM> Failed to create item. " + command[1], ChatTone.TOP_LEFT, Color.Yellow));
                                    }
                                }
                                break;
                            }
                        #endregion
                        #region Life
                        case "/life":
                            {
                                pClient.Character.RecalculateAttributes();
                                pClient.Character.Life = pClient.Character.MaxLife;
                                break;
                            }
                        #endregion
                        #region Mana
                        case "/mana":
                            {
                                pClient.Character.Mana = pClient.Character.MaxMana;
                                break;
                            }
                        #endregion
                        #region Action
                        case "/action":
                            {
                                if (command.Length < 2)
                                    return;
                                pClient.Character.GameAction.ProcessAction(uint.Parse(command[1]), pClient.Character, pClient.Character, null, null);
                                break;
                            }
                        #endregion
                        #region Profession
                        case "/pro":
                            {
                                if (command.Length < 2)
                                    return;

                                pClient.Character.SetProfession(ushort.Parse(command[1]));
                                break;
                            }
                        #endregion
                        #region Class set to bag / clear set items
                        case "/setpro":
                            {
                                MaxClass(pClient.Character, command.Length > 1 ? command[1].Trim() : "", false);
                                break;
                            }
                        case "/clearset":
                            {
                                ClearSetItems(pClient.Character);
                                pClient.Character.Send("PM> Set items removed from your bag.", ChatTone.TOP_LEFT);
                                break;
                            }
                        #endregion
                        #region Max Class
                        case "/botpk":
                            {
                                // /botpk salir | /botpk entrar (ultima configuracion) | /botpk idmode player|monster
                                Character me = pClient.Character;
                                string sub = command.Length > 1 ? command[1].Trim().ToLower() : "";
                                if (sub == "salir")
                                {
                                    if (MsgServer.Structures.PkBotManager.SessionOf(me) == null) me.Send("PK Bot: no estas en una sala.", ChatTone.TOP_LEFT);
                                    else MsgServer.Structures.PkBotManager.Stop(me);
                                }
                                else if (sub == "entrar")
                                    MsgServer.Structures.PkBotManager.Start(me, MsgServer.Structures.PkBotManager.ConfigOf(me));
                                else if (sub == "portal")
                                {
                                    // /botpk portal            -> el portal queda donde estas parado (dentro de la sala)
                                    // /botpk portal <x> <y> [aspecto]
                                    ushort px, py, pl;
                                    if (command.Length > 3 && ushort.TryParse(command[2], out px) && ushort.TryParse(command[3], out py))
                                    { MsgServer.Structures.PkBotManager.PortalX = px; MsgServer.Structures.PkBotManager.PortalY = py; if (command.Length > 4 && ushort.TryParse(command[4], out pl)) MsgServer.Structures.PkBotManager.PortalLook = pl; }
                                    else if (MsgServer.Structures.PkBotManager.InRoom(me)) { MsgServer.Structures.PkBotManager.PortalX = me.MapX; MsgServer.Structures.PkBotManager.PortalY = me.MapY; }
                                    else { me.Send("PK Bot: entra a la sala y parate donde quieras el portal, o usa /botpk portal x y", ChatTone.TOP_LEFT); break; }
                                    MsgServer.Structures.PkBotManager.SavePortal();
                                    me.Send(string.Format("PK Bot: portal en ({0},{1}) aspecto {2}. Se ve en la proxima sala.", MsgServer.Structures.PkBotManager.PortalX, MsgServer.Structures.PkBotManager.PortalY, MsgServer.Structures.PkBotManager.PortalLook), ChatTone.TOP_LEFT);
                                }
                                else if (sub == "idmode")
                                {
                                    MsgServer.Structures.PkBotManager.BotIdBase = (command.Length > 2 && command[2].Trim().ToLower() == "monster") ? 400000u : 3900000u;
                                    me.Send("PK Bot: ids del bot desde " + MsgServer.Structures.PkBotManager.BotIdBase, ChatTone.TOP_LEFT);
                                }
                                else
                                    me.Send("PM> Use: /botpk entrar | /botpk salir | /botpk portal [x y [aspecto]] | /botpk idmode player|monster", ChatTone.TOP_LEFT);
                                break;
                            }
                        case "/maxpro":
                            {
                                MaxClass(pClient.Character, command.Length > 1 ? command[1].Trim() : "");
                                break;
                            }
                        #endregion
                        #region Garments (disfraces)
                        case "/garments":
                            {
                                // /garments 1, /garments 2, ... pone en la bolsa una pagina de disfraces (uno por nombre).
                                Character me = pClient.Character;
                                var list = ServerKernel.Itemtype.Values
                                    .Where(x => x.Type / 1000 >= 181 && x.Type / 1000 <= 199 && MsgServer.Structures.ClientItems.Known(x.Type))
                                    .GroupBy(x => x.Name).Select(g => g.OrderBy(x => x.Type).First())
                                    .OrderBy(x => x.Type).ToList();
                                int page = 1;
                                if (command.Length > 1) int.TryParse(command[1].Trim(), out page);
                                int space = me.Inventory.RemainingSpace();
                                if (space <= 0)
                                {
                                    me.Send("PM> garments: la bolsa esta llena. Usa /clearset o vacia la bolsa.", ChatTone.TOP_LEFT);
                                    break;
                                }
                                int perPage = space;
                                int pages = (list.Count + perPage - 1) / perPage;
                                if (page < 1) page = 1;
                                int added = 0;
                                foreach (var gt in list.Skip((page - 1) * perPage).Take(perPage))
                                    if (CreateMaxItem(me, gt.Type, 0, 0, 0, 0, 0) != null)
                                        added++;
                                me.Send(string.Format("PM> garments: {0} disfraces en la bolsa (pagina {1} de {2}, total {3}).",
                                    added, page, pages, list.Count), ChatTone.TOP_LEFT);
                                break;
                            }
                        case "/cleargarments":
                            {
                                Character me = pClient.Character;
                                foreach (var it in me.Inventory.Items.Values.Where(x => x.Type / 1000 >= 181 && x.Type / 1000 <= 199).ToList())
                                    me.Inventory.Remove(it.Identity);
                                me.Send("PM> Disfraces borrados de la bolsa.", ChatTone.TOP_LEFT);
                                break;
                            }
                        #endregion
                        #region Max Guild
                        case "/maxguild":
                            {
                                // /maxguild NombreDelGuild -> crea el guild (si no tienes) y lo pone al maximo:
                                // 5 arsenales con 10.000.000+ de donacion (3 BP cada uno = 15 BP), fondos 2.000.000.000.
                                Character me = pClient.Character;
                                if (me.Syndicate == null)
                                {
                                    if (command.Length < 2)
                                    {
                                        me.Send("PM> Use: /maxguild NombreDelGuild", ChatTone.TOP_LEFT);
                                        break;
                                    }
                                    me.CreateSyndicate(command[1].Trim(), 0);
                                    if (me.Syndicate == null)
                                    {
                                        me.Send("PM> maxguild FAILED: no se pudo crear el guild (nombre invalido o ya usado).", ChatTone.TOP_LEFT);
                                        break;
                                    }
                                }
                                else if (me.SyndicateMember == null || me.SyndicateMember.Position != SyndicateRank.GUILD_LEADER)
                                {
                                    me.Send("PM> maxguild FAILED: debes ser el lider del guild.", ChatTone.TOP_LEFT);
                                    break;
                                }

                                Syndicate syn = me.Syndicate;
                                syn.SilverDonation = 2000000000;
                                if (syn.Arsenal == null) syn.Arsenal = new Arsenal(syn);

                                // 5 arsenales; cada uno con 8 items Super +12 (2 SDG) = ~10.900.000 de donacion -> 3 BP
                                uint[][] poles =
                                {
                                    new uint[] { (uint) TotemPoleType.TOTEM_HEADGEAR, 118309 },
                                    new uint[] { (uint) TotemPoleType.TOTEM_ARMOR, 130309 },
                                    new uint[] { (uint) TotemPoleType.TOTEM_WEAPON, 410439 },
                                    new uint[] { (uint) TotemPoleType.TOTEM_NECKLACE, 120269 },
                                    new uint[] { (uint) TotemPoleType.TOTEM_RING, 150269 }
                                };
                                int inscribed = 0;
                                foreach (var pl in poles)
                                {
                                    var type = (TotemPoleType) pl[0];
                                    syn.Arsenal.ForceOpen(type);
                                    TotemPole pole;
                                    if (!syn.Arsenal.Poles.TryGetValue(type, out pole))
                                        continue;
                                    int have = pole.Items.Values.Count(x => x.PlayerIdentity == me.Identity);
                                    DbItemtype info;
                                    if (!ServerKernel.Itemtype.TryGetValue(pl[1], out info))
                                        continue;
                                    for (int i = have; i < 8; i++)
                                    {
                                        // Item sin dueno en la bolsa: solo existe para el arsenal del guild.
                                        var db = new DbItem
                                        {
                                            Type = pl[1], PlayerId = 0, Amount = info.AmountLimit, AmountLimit = info.AmountLimit,
                                            Gem1 = 13, Gem2 = 13, Magic3 = 12, ReduceDmg = 7, AddLife = 255,
                                            Color = 3, StackAmount = 1, Position = 0
                                        };
                                        var it = new Item(me, db);
                                        it.Save();
                                        if (syn.Arsenal.ForceInscribe(it, me))
                                            inscribed++;
                                    }
                                }
                                syn.Arsenal.UpdatePoles();
                                syn.Arsenal.SendBattlePower();
                                syn.Arsenal.SendArsenal(me);
                                me.RecalculateAttributes();
                                me.Send(string.Format("PM> Guild {0}: {1} items en el arsenal, BP del guild {2} (te toca {3}), fondos {4}.",
                                    syn.Name, inscribed, syn.Arsenal.BattlePower, syn.Arsenal.SharedBattlePower(me), syn.SilverDonation),
                                    ChatTone.TOP_LEFT);
                                break;
                            }
                        #endregion
                        #region Max Clan
                        case "/maxclan":
                            {
                                // /maxclan NombreDelClan  -> crea el clan (si no tienes) y lo pone al maximo:
                                // nivel 5, torre de BP 4 y 2.000.000.000 de fondos.
                                Character me = pClient.Character;
                                if (me.Family == null)
                                {
                                    if (command.Length < 2)
                                    {
                                        me.Send("PM> Use: /maxclan NombreDelClan", ChatTone.TOP_LEFT);
                                        break;
                                    }
                                    string clanName = command[1].Trim();
                                    if (!me.CreateFamily(clanName, 0, 0) || me.Family == null)
                                    {
                                        me.Send("PM> maxclan FAILED: no se pudo crear el clan '" + clanName + "' (nombre invalido o ya usado).", ChatTone.TOP_LEFT);
                                        break;
                                    }
                                }
                                else if (me.FamilyMember == null || me.FamilyMember.Position != FamilyRank.CLAN_LEADER)
                                {
                                    me.Send("PM> maxclan FAILED: debes ser el lider del clan.", ChatTone.TOP_LEFT);
                                    break;
                                }
                                me.Family.Level = 5;
                                me.Family.BpTower = 4;
                                me.Family.MoneyFunds = 2000000000;
                                me.Family.Save();
                                me.Family.SendFamily(me);
                                me.Send(string.Format("PM> Clan {0}: nivel {1}, torre BP {2}, fondos {3}.", me.Family.Name,
                                    me.Family.Level, me.Family.BpTower, me.Family.MoneyFunds), ChatTone.TOP_LEFT);
                                break;
                            }
                        #endregion
                        #region Max All (extras al maximo)
                        case "/maxall":
                            {
                                if (command.Length > 1)
                                    MaxClass(pClient.Character, command[1].Trim());
                                MaxExtras(pClient.Character);
                                break;
                            }
                        #endregion
                        #region Max Ninja
                        case "/ninja":
                            {
                                MaxClass(pClient.Character, "ninja");
                                break;
                            }
                        #endregion
                        #region Effect
                        case "/addeffect":
                            {
                                if (command.Length < 2)
                                    return;
                                MsgName sPacket = new MsgName();
                                sPacket.Identity = pClient.Character.Identity;
                                sPacket.Action = StringAction.ROLE_EFFECT;
                                sPacket.Append(command[1]);
                                pClient.Send(sPacket);
                                break;
                            }
                        #endregion
                        #region Stamina Points
                        case "/sp":
                            {
                                if (command.Length < 2)
                                    return;
                                byte stamina = byte.Parse(command[1]);
                                if (stamina > 150)
                                    stamina = 150;
                                pClient.Character.Stamina = stamina;
                                break;
                            }
                        #endregion
                        #region Xp
                        case "/xp":
                            {
                                pRole.SetXp(100);
                                pRole.BurstXp();
                                break;
                            }
                        #endregion
                        #region Open Dialog
                        case "/dialog":
                            {
                                if (command.Length < 2)
                                    return;
                                MsgAction act = new MsgAction(pClient.Identity, ushort.Parse(command[1]), 0, 0, GeneralActionType.OPEN_WINDOW);
                                pClient.Send(act);
                                break;
                            }
                        #endregion
                        #region Open Interface
                        case "/interface":
                            {
                                if (command.Length < 2)
                                    return;
                                MsgAction act = new MsgAction(pClient.Identity, ushort.Parse(command[1]), 0, 0, GeneralActionType.OPEN_CUSTOM);
                                pClient.Send(act);
                                break;
                            }
                        #endregion
                        #region Award Exp
                        case "/awardexp":
                            {
                                if (command.Length < 2)
                                    return;
                                pClient.Character.AwardExperience(long.Parse(command[1]));
                                break;
                            }
                        #endregion
                        #region Award Magic
                        case "/awardmagic":
                            {
                                if (command.Length < 2)
                                    return;
                                ushort magic = ushort.Parse(command[1]);
                                byte level = 0;
                                if (command.Length >= 3)
                                    level = byte.Parse(command[2]);

                                if (pClient.Character != null)
                                    pClient.Character.Magics.Create(magic, level);
                                return;
                            }
                        #endregion
                        #region Rebirth
                        case "/rebirth":
                            {
                                //if (command.Length == 1)
                                //    pClient.Character.Rebirth((ushort)(pClient.Character.Profession / 10 * 10 + 1), 0);
                                //if (command.Length == 2)
                                //    pClient.Character.Rebirth(ushort.Parse(command[1]), 0);
                                //if (command.Length >= 3)
                                //    pClient.Character.Rebirth(ushort.Parse(command[1]), ushort.Parse(command[2]));
                                return;
                            }
                        #endregion
                        #region Award Exp Ball

                        case "/awardexpball":
                            pRole.AwardExperience(ServerKernel.GetExpBallExperience(pRole.Level));
                            break;

                        #endregion
                        #region Check Char Status
                        case "/userstatus":
                            {
                                pRole.Send(string.Format("Total Battle Power: {0} Pure Battle Power: {1} Mentor Battle Power: {2}", pRole.BattlePower, pRole.BattlePower - 0, 0/*pRole.SharedBattlePower, pRole.SharedBattlePower*/), ChatTone.TALK);
                                pRole.Send(string.Format("HP:{0} MP:{1} MaxLife:{2} MaxMana:{3}", pRole.Life, pRole.Mana, pRole.MaxLife, pRole.MaxMana), ChatTone.TALK);
                                pRole.Send(string.Format("Atk:{0}/{5} MAtk: {4} Def:{1} MDef:{2} MDefBonus:{3}", pRole.MinAttack, pRole.Defense, pRole.MagicDefense, pRole.MagicDefenseBonus, pRole.MagicAttack, pRole.MaxAttack), ChatTone.TALK);
                                pRole.Send(string.Format("Dex:{0} HitRate:{1}", pRole.Dexterity, pRole.AttackHitRate), ChatTone.TALK);
                                pRole.Send(string.Format("Final Atk:{0} MAtk:{1} Def:{2} MDef:{3}", pRole.AddFinalAttack, pRole.AddFinalMagicAttack, pRole.AddFinalDefense, pRole.AddFinalMagicDefense), ChatTone.TALK);
                                break;
                            }
                        #endregion
                        #region Bless
                        case "/bless":
                            {
                                if (command.Length < 2) return;
                                pClient.Character.UpdateClient(ClientUpdateType.ONLINE_TRAINING, byte.Parse(command[1]), false);
                                return;
                            }
                        #endregion
                        #region Reload Action
                        case "/reloadaction":
                            {
                                if (command.Length < 2)
                                    return;

                                uint idAction = uint.Parse(command[1]);

                                ActionStruct pAct = ServerKernel.GameActions.Values.FirstOrDefault(x => x.Id == idAction);
                                if (pAct == null)
                                    return;

                                DbGameAction newAct = new GameActionRepo().GetById(idAction);
                                if (newAct == null) return;

                                if (ServerKernel.GameActions.Remove(idAction))
                                {
                                    pAct = new ActionStruct
                                    {
                                        Id = newAct.Identity,
                                        IdNext = newAct.IdNext,
                                        IdNextfail = newAct.IdNextfail,
                                        Type = newAct.Type,
                                        Data = newAct.Data,
                                        Param = newAct.Param
                                    };
                                    ServerKernel.GameActions.Add(pAct.Id, pAct);
                                }
                                return;
                            }
                        #endregion
                        #region Check Interaction
                        case "/msginteract":
                        {
                            if (command.Length < 3)
                            {
                                return;
                            }
                            InteractionType pType = (InteractionType) uint.Parse(command[1]);
                            uint dwVal = uint.Parse(command[2]);
                            MsgInteract pMsg0 = new MsgInteract
                            {
                                EntityIdentity = pRole.Identity,
                                TargetIdentity = pRole.Identity,
                                Action = pType,
                                Data = dwVal
                            };
                            pRole.Send(pMsg0);
                            break;
                        }
                        #endregion
                        #region Award Study
                        case "/awardstudy":
                        {
                            if (command.Length < 2)
                                return;
                            long parse = long.Parse(command[1]);
                            if (parse < 0)
                                parse *= -1;
                            pClient.Character.StudyPoints += (uint) parse;
                            MsgSubPro psmsm = new MsgSubPro();
                            psmsm.Action = SubClassActions.UPDATE_STUDY;
                            psmsm.WriteUShort((ushort) parse, 14);
                            pRole.Send(psmsm);
                            break;
                        }
                        #endregion
                        #region Create Generator
                        case "/creategen":
                        {
                            pRole.Send("Attention, use this command only on localhost tests or the generator thread may crash.");
                            // mobid mapid mapx mapy boundcx boundcy maxnpc rest maxpergen
                            string[] szComs = pMsg.Message.Split(' ');
                            if (szComs.Length < 10)
                            {
                                pRole.Send("/creategen mobid mapid mapx mapy boundcx boundcy maxnpc rest maxpergen");
                                return;
                            }

                            ushort idMob = ushort.Parse(szComs[1]);
                            uint idMap = uint.Parse(szComs[2]);
                            ushort mapX = ushort.Parse(szComs[3]);
                            ushort mapY = ushort.Parse(szComs[4]);
                            ushort boundcx = ushort.Parse(szComs[5]);
                            ushort boundcy = ushort.Parse(szComs[6]);
                            ushort maxNpc = ushort.Parse(szComs[7]);
                            ushort restSecs = ushort.Parse(szComs[8]);
                            ushort maxPerGen = ushort.Parse(szComs[9]);

                            DbGenerator newGen = new DbGenerator
                            {
                                Mapid = idMap,
                                Npctype = idMob,
                                BoundX = mapX,
                                BoundY = mapY,
                                BoundCx = boundcx,
                                BoundCy = boundcy, 
                                MaxNpc = maxNpc,
                                RestSecs = restSecs,
                                MaxPerGen = maxPerGen,
                                BornX = 0,
                                BornY = 0, 
                                TimerBegin = 0, 
                                TimerEnd = 0
                            };

                            if (!new GeneratorRepository().SaveOrUpdate(newGen))
                            {
                                pRole.Send("Could not save generator.", ChatTone.TALK);
                                return;
                            }

                            Generator pGen = new Generator(newGen);
                            pGen.Create();
                            ServerKernel.Generators.Add(pGen);
                            pGen.FirstGeneration();
                            break;
                        }
                        #endregion
                        #region Find Monster
                        case "/findmob":
                        {
                            foreach (var mob in pRole.Map.GameObjects.Values)
                            {
                                if (mob.Name == command[1])
                                    pRole.Send(string.Format("Name: {0}, MapX: {1}, MapY: {2}", mob.Name, mob.MapX, mob.MapY), ChatTone.TALK);
                            }
                            return;
                        }
                        #endregion
                        #region Test MsgTalk
                        case "/msgtalk":
                        {
                            if (command.Length < 3)
                                return;

                            ChatTone tone = (ChatTone)ushort.Parse(command[1]);
                            string msg = command[2];

                            pClient.Send(new MsgTalk(msg, tone, Color.Yellow));
                            return;
                        }
                        #endregion
                        #region Test WarFlag
                        case "/warflag":
                        {
                            if (command.Length < 2)
                                return;

                            MsgWarFlag pWarFlag = new MsgWarFlag();
                            pWarFlag.Type = (WarFlagType) uint.Parse(command[1]);
                            switch(pWarFlag.Type)
                            {
                                //case (WarFlagType)7:
                                //case WarFlagType.WAR_FLAG_BASE_RANK:
                                //case WarFlagType.WAR_FLAG_TOP_4:
                                default:
                                    {
                                        pWarFlag.IsWar = true;
                                        pWarFlag.WriteUShort(25001, 8);
                                        break;
                                    }
                                case (WarFlagType)6:
                                    {
                                        pWarFlag.WriteUInt(pClient.Identity, 8);
                                        break;
                                    }
                            }
                            pClient.Send(pWarFlag);
                            break;
                        }
                        #endregion
                        #region DailyReset
                        case "/dailyreset":
                        {
                            foreach (var plr in ServerKernel.Players.Values)
                            {
                                plr.Character.DailyReset();
                            }

                            foreach (var arena in ServerKernel.ArenaRecord.Values)
                            {
                                DbUser dbUsr = Database.Characters.SearchByIdentity(arena.PlayerIdentity);
                                if (dbUsr == null)
                                {
                                    arena.Delete();
                                    continue;
                                }

                                arena.LastRanking = arena.Ranking;
                                arena.LastSeasonPoints = arena.Points;
                                arena.LastSeasonWins = arena.TodayWins;
                                arena.LastSeasonsLoses = arena.TodayLoses;

                                arena.TodayWins = 0;
                                arena.TodayLoses = 0;
                                arena.Points = ServerKernel.ArenaQualifier.GetStartupPoints(dbUsr.Level);
                                arena.Level = dbUsr.Level;
                                arena.Lookface = dbUsr.Lookface;
                                arena.Profession = dbUsr.Profession;
                                arena.PlayerName = dbUsr.Name;
                                arena.Save();
                            }
                            return;
                        }
                        #endregion
                        #region Test MsgDetainItemInfo
                        case "/detaintest":
                        {
                            MsgDetainItemInfo pPacket = new MsgDetainItemInfo();
                            pPacket.WriteUInt(1, 4);
                            pPacket.WriteUInt(5, 8);
                            pPacket.WriteUInt(421439, 12);
                            pPacket.WriteUShort(4099, 16);
                            pPacket.WriteUShort(4099, 18);
                            pPacket.Mode = DetainMode.DETAIN_PAGE;
                            pPacket.WriteByte(13, 28);
                            pPacket.WriteByte(13, 29);
                            pPacket.WriteByte(37, 37); // plus
                            pPacket.WriteByte(38, 38); // bless
                            pPacket.WriteByte(1, 39); // bound
                            pPacket.WriteByte(40, 40); // Enchant
                            pPacket.WriteUInt(1000002, 56);
                            pPacket.WriteString("NUNUNUNU", 16, 60);
                            pPacket.WriteUInt(1000003, 76);
                            pPacket.WriteString("NUUNUNU2", 16, 80);
                            pPacket.WriteUInt(20161225, 96);
                            //pPacket.WriteUShort(3, 98);
                            //pPacket.WriteUShort(1, 100);
                            //pPacket.WriteUShort(4, 102);
                            pPacket.WriteUShort(104, 104); // value
                            pPacket.WriteUInt(2, 108);
                            pClient.Send(pPacket);
                            break;
                        }
                        #endregion
                    }
                }
                if (pRole.IsGm)
                {
                    switch (command[0])
                    {
                        #region Cmd
                        case "/cmd":
                            {
                                if (command.Length < 3) return;

                                switch (command[1])
                                {
                                    case "broadcast":
                                        ServerKernel.SendMessageToAll(command[2], ChatTone.CENTER);
                                        break;
                                }
                                return;
                            }
                        #endregion
                        #region Unstuck
                        case "/unstuck":
                        case "/parar":
                            {
                                var me = pClient.Character;
                                MsgServer.Structures.AutoTest.LeaveBooth(me);
                                me.Send("[UNSTUCK] Estado de vendedor/sentado quitado: ya puedes moverte.", ChatTone.TALK);
                                break;
                            }
                        #endregion
                        #region Infinite
                        case "/infinito":
                        case "/god":
                            {
                                MsgServer.Structures.Infinite.Toggle(pClient.Character, string.Join(" ", commandFullParameters.Skip(1)));
                                break;
                            }
                        #endregion
                        #region Bag
                        case "/bag":
                            {
                                MsgServer.Structures.AutoTest.Bag(pClient.Character, command.Length > 1 && command[1].Trim() == "purge");
                                break;
                            }
                        #endregion
                        #region ClearBag
                        case "/clearbag":
                            {
                                MsgServer.Structures.AutoTest.ClearBag(pClient.Character, false);
                                break;
                            }
                        case "/clearequip":
                            {
                                MsgServer.Structures.AutoTest.ClearBag(pClient.Character, true);
                                break;
                            }
                        #endregion
                        #region AutoTest
                        case "/autotest":
                            {
                                MsgServer.Structures.AutoTest.Handle(pClient.Character, string.Join(" ", commandFullParameters.Skip(1)));
                                break;
                            }
                        #endregion
                        #region Chgmap
                        case "/chgmap":
                            {
                                if (command.Length < 3)
                                {
                                    pRole.Send("/chgmap mapid x y");
                                    return;
                                }

                                string[] coords = command[2].Split(' ');
                                if (coords.Length < 2) return;

                                uint mapid = uint.Parse(command[1]);
                                ushort x = ushort.Parse(coords[0]);
                                ushort y = ushort.Parse(coords[1]);

                                pRole.ChangeMap(x, y, mapid, false);
                                break;
                            }
                        #endregion
                        #region Find
                        case "/find":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                uint mapid = 0;
                                ushort x = 0;
                                ushort y = 0;

                                foreach (var plr in ServerKernel.Players.Values)
                                {
                                    if (plr.Character.Name == command[1])
                                    {
                                        mapid = plr.Character.MapIdentity;
                                        x = plr.Character.MapX;
                                        y = plr.Character.MapY;
                                        break;
                                    }
                                }

                                pRole.ChangeMap(x, y, mapid);
                                break;
                            }
                        #endregion
                        #region Kickout
                        case "/kickout":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                Client plr = ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                                if (plr == null) return;

                                plr.Character.Send(string.Format("You have been kicked by {0}.", pRole.Name));
                                plr.Disconnect();
                                break;
                            }
                        #endregion
                        #region Ban
                        case "/ban":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                Client target =
                                    ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                                if (target == null) return;

                                //AccountRepository repo = new AccountRepository();
                                //DbAccount dbAcc = repo.SearchByIdentity(target.AccountIdentity);

                                //if (dbAcc == null) return;

                                //dbAcc.Lock = 1;
                                //repo.SaveOrUpdate(dbAcc);
                                target.Character.Ban();

                                target.Character.Send(string.Format("You have been banned by {0}.", pRole.Name));
                                //pClient.Character.Send("User banned.");
                                //target.Disconnect();
                                ServerKernel.Log.SaveLog(string.Format("User {0} has been banned.", target.Character.Name), true,
                                    LogType.MESSAGE);
                                break;
                            }
                        #endregion
                        #region Bring
                        case "/bring":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                if (command[1].ToLower() == "all")
                                {
                                    foreach (var plr0 in ServerKernel.Players.Values)
                                        if (plr0.Character.MapIdentity != 1036 && !plr0.Character.Map.IsTrainingMap())
                                            plr0.Character.ChangeMap(pClient.Character.MapX, pClient.Character.MapY, pClient.Character.MapIdentity);
                                    return;
                                }

                                Client plr = ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                                if (plr == null) return;

                                if (plr.Character == null || plr.Character.MapIdentity == 1036)
                                    return;

                                plr.Character.ChangeMap(pClient.Character.MapX, pClient.Character.MapY, pClient.Character.MapIdentity);
                                return;
                            }
                        #endregion
                        #region Broadcast
                        case "/broadcast":
                            {
                                string[] msg = pMsg.Message.Split(new[] { ' ' }, 2);

                                if (msg.Length < 2)
                                    return;

                                ServerKernel.Broadcast.Push(msg[1]);
                                break;
                            }
                        #endregion
                        #region Reload Generators
                        case "/reloadgen":
                            {
                                ServerKernel.SendMessageToAll("Server is reloading respawns! Please do not attack monsters."
                                    , ChatTone.TALK);
                                foreach (var gen in ServerKernel.Generators)
                                {
                                    gen.Deactivate();
                                }
                                foreach (var gen in ServerKernel.Generators)
                                {
                                    gen.FirstGeneration();
                                }
                                ServerKernel.SendMessageToAll("Server has reloaded respawns. You can continue your hunting."
                                    , ChatTone.TALK);
                                return;
                            }
                        #endregion
                        #region Player

                        case "/player":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                int nCount = 0;
                                if (command[1].ToLower() == "all")
                                {
                                    nCount = ServerKernel.Players.Values.Count;
                                    pRole.Send(string.Format("Total players: {0} Max Players: {1}", nCount,
                                        ServerKernel.OnlineRecord));
                                    return;
                                }
                                if (command[1].ToLower() == "map")
                                {
                                    nCount = pRole.Map.Players.Count;
                                    pRole.Send(string.Format("Total map players: {0}", nCount));
                                    return;
                                }
                                pRole.Send("Invalid command param");
                                return;
                            }

                        #endregion
                        #region Botjail

                        case "/botjail":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                Client plr = ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                                if (plr == null) return;

                                plr.Character.ChangeMap(31, 73, 6003);
                                plr.Character.SetRecordPos(6003, 31, 73);
                                return;
                            }

                        #endregion
                        #region State

                        case "/state":
                            {
                                if (command.Length < 2 || command[1] == pRole.Name) return;

                                //int nCount = 0;
                                if (command[1].ToLower() == "visible")
                                {
                                    pRole.Invisible = false;
                                    pRole.Screen.RefreshSpawnForObservers();
                                    return;
                                }
                                if (command[1].ToLower() == "invisible")
                                {
                                    pRole.Invisible = true;
                                    pRole.Screen.RefreshSpawnForObservers();
                                    return;
                                }
                                pRole.Send("Invalid command param");
                                break;
                            }

                        #endregion
                        #region Check Char Status
                        case "/userstatus":
                            {
                                if (command.Length >= 2)
                                {
                                    Client pUserClient = ServerKernel.Players.Values.FirstOrDefault(x => x.Character != null && x.Character.Name == command[1]);
                                    if (pUserClient == null) return;
                                    Character pUser = pUserClient.Character;

                                    pRole.Send(string.Format("Total Battle Power: {0} Pure Battle Power: {1} Mentor Battle Power: {2}",
                                            pUser.BattlePower, pUser.BattlePower - pUser.SharedBattlePower,
                                            pUser.SharedBattlePower), ChatTone.TALK);
                                    pRole.Send(string.Format("HP:{0} MP:{1} MaxLife:{2} MaxMana:{3}", pUser.Life, pUser.Mana,
                                            pUser.MaxLife, pUser.MaxMana), ChatTone.TALK);
                                    pRole.Send(string.Format("Atk:{0}/{5} MAtk: {4} Def:{1} MDef:{2} MDefBonus:{3}",
                                            pUser.MinAttack, pUser.Defense, pUser.MagicDefense, pUser.MagicDefenseBonus,
                                            pUser.MagicAttack, pUser.MaxAttack), ChatTone.TALK);
                                    pRole.Send(string.Format("Dex:{0} HitRate:{1}", pUser.Dexterity, pUser.AttackHitRate),
                                        ChatTone.TALK);
                                    pRole.Send(string.Format("Final Atk:{0} MAtk:{1} Def:{2} MDef:{3}", pUser.AddFinalAttack,
                                            pUser.AddFinalMagicAttack, pUser.AddFinalDefense, pUser.AddFinalMagicDefense),
                                        ChatTone.TALK);
                                    return;
                                }
                                break;
                            }
                        #endregion
                        #region Silence
                        case "/silence":
                        {
                            if (command.Length < 2 || command[1] == pRole.Name) return;

                            Client plr = ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                            if (plr == null) return;

                            int nTime = 600;
                            if (command.Length >= 3)
                                int.TryParse(command[2], out nTime);

                            if (nTime < 600)
                                nTime = 600;

                            plr.Character.Silence(nTime);
                            plr.SendMessage(string.Format("You have been silenced for {0} seconds.", nTime), ChatTone.TALK);
                            return;
                        }

                        #endregion
                        #region Arena Ban
                        case "/qualifierban":
                        {
                            if (command.Length < 2 || command[1] == pRole.Name) return;

                            Client plr =
                                ServerKernel.Players.Values.FirstOrDefault(
                                    x => x.Character != null && x.Character.Name == command[1]);
                            if (plr == null) return;

                            plr.Character.ArenaQualifier.SetLock();
                            plr.SendMessage("You have been banned from Arena Qualifier.");
                            pRole.Send("You have banned the user from the arena qualifier.");
                            return;
                        }

                            #endregion
                    }
                }
                switch (command[0])
                {
                    #region Disconnection

                    case "/dc":
                    case "/disconnect":
                        pRole.Disconnect();
                        return;

                        #endregion
                    #region Revive
                    case "/revive":
                    {
                        if (pClient.Character.CanRevive()) pClient.Character.Reborn(true);
                        return;
                    }
                    #endregion
                    #region Check Char Status

                    case "/userstatus":
                    {
                        pRole.Send(
                            string.Format("Total Battle Power: {0} Pure Battle Power: {1} Mentor Battle Power: {2}",
                                pRole.BattlePower, pRole.BattlePower - pRole.SharedBattlePower, pRole.SharedBattlePower),
                            ChatTone.TALK);
                        pRole.Send(
                            string.Format("HP:{0} MP:{1} MaxLife:{2} MaxMana:{3}", pRole.Life, pRole.Mana, pRole.MaxLife,
                                pRole.MaxMana), ChatTone.TALK);
                        pRole.Send(
                            string.Format("Atk:{0}/{5} MAtk: {4} Def:{1} MDef:{2} MDefBonus:{3}", pRole.MinAttack,
                                pRole.Defense, pRole.MagicDefense, pRole.MagicDefenseBonus, pRole.MagicAttack,
                                pRole.MaxAttack), ChatTone.TALK);
                        pRole.Send(string.Format("Dex:{0} HitRate:{1}", pRole.Dexterity, pRole.AttackHitRate),
                            ChatTone.TALK);
                        pRole.Send(
                            string.Format("Final Atk:{0} MAtk:{1} Def:{2} MDef:{3}", pRole.AddFinalAttack,
                                pRole.AddFinalMagicAttack, pRole.AddFinalDefense, pRole.AddFinalMagicDefense),
                            ChatTone.TALK);
                        break;
                    }

                        #endregion
                    #region Report

                    case "/report":
                    {
                        if (command.Length < 3 || command[1] == pRole.Name) return;
                        Client plr = ServerKernel.Players.Values.FirstOrDefault(x => x.Character.Name == command[1]);
                        if (plr == null)
                        {
                            pRole.Send(string.Format("Target {0} not found.", command[1]));
                            return;
                        }
                        ServerKernel.Log.GmLog("Report", string.Format("{0} has reported {1} for: {2}",
                            pRole.Name, command[1], command[2]));
                        pRole.Send("Your report request has been registered.");
                        break;
                    }

                        #endregion
                    #region Report Bug
                    case "/reportbug":
                    {
                        string[] report = pMsg.Message.Split(new[] { ' ' }, 2);
                        if (report.Length < 2)
                            return;
                        ServerKernel.Log.GmLog("BugReport", string.Format("{0} reported: {1}", pRole.Name, command[1]));
                        pRole.Send("Your bug report has been registered.");
                        break;
                    }
                    #endregion
                }
            }
            catch (Exception ex)
            {
                ServerKernel.Log.SaveLog(ex.ToString(), false, LogType.EXCEPTION);
            }
        }
    }
}
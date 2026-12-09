using System;
using System.Linq;
using System.Threading.Tasks;
using MsgServer.Structures.Entities;
using ServerCore.Common;
using ServerCore.Common.Enums;

namespace MsgServer.Structures
{
    /// <summary>/infinito: vida, mana, estamina, XP y durabilidad del equipo siempre al maximo (solo para el PM que lo activa).</summary>
    public static class Infinite
    {
        public static void Toggle(Character me, string args)
        {
            args = (args ?? "").Trim().ToLowerInvariant();
            bool turnOn = args == "on" || (args != "off" && !me.Infinite);
            if (!turnOn)
            {
                me.Infinite = false;
                me.Send("[INFINITO] Desactivado.", ChatTone.TALK);
                return;
            }
            if (me.Infinite)
            {
                me.Send("[INFINITO] Ya estaba activo. /infinito off lo desactiva.", ChatTone.TALK);
                return;
            }
            me.Infinite = true;
            Refill(me);
            me.Send("[INFINITO] ACTIVADO: vida, mana, estamina, XP y durabilidad del equipo al maximo y sin bajar. /infinito off lo desactiva.", ChatTone.TALK);
            Task.Run(async () =>
            {
                while (me.Infinite && me.Owner != null)
                {
                    try { Refill(me); } catch { }
                    await Task.Delay(400);
                }
                me.Infinite = false;
            });
        }

        private static void Refill(Character me)
        {
            if (!me.IsAlive) return;
            if (me.Life < me.MaxLife) me.Life = me.MaxLife;
            if (me.Mana < me.MaxMana) me.Mana = me.MaxMana;
            if (me.Stamina < 100) me.Stamina = 100;
            if (me.XpPoints < 100) me.SetXp(100);
            foreach (var it in me.Equipment.Items.Values.ToList())
            {
                if (it.MaximumDurability > 0 && it.Durability < it.MaximumDurability)
                {
                    it.Durability = it.MaximumDurability;
                    me.Send(it.InformationPacket(true));
                }
            }
        }
    }
}

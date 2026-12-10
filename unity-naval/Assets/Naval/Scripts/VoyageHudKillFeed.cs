using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Galleon
{
    public sealed partial class VoyageHud
    {
        const int KillFeedCapacity = 5;
        const int FleetFeedCapacity = 8;
        const float KillFeedSeconds = 6f;
        static readonly Color32 FriendlyName = new(0x85, 0xd9, 0xf3, 255);
        static readonly Color32 EnemyName = new(0xff, 0x99, 0x85, 255);
        static readonly Vector2 LeftMiddle = new(0f, .5f);

        sealed class KillRow
        {
            public RectTransform Panel;
            public TextMeshProUGUI Attacker, Weapon, Victim;
            public RawImage Icon;
        }

        struct KillEntry
        {
            public string Attacker, Victim;
            public Color32 AttackerColor, VictimColor;
            public CrewKillWeapon Weapon;
            public bool ShipSunk;
            public bool TeamKill;
            public float Expires;
        }

        RectTransform killFeed;
        Texture2D killFeedAtlas;
        readonly List<KillRow> killRows = new(FleetFeedCapacity);
        readonly List<KillEntry> recentKills = new(FleetFeedCapacity);

        void BuildKillFeed()
        {
            killFeed = Box(gameplay, "KillFeed", Vector2.one, new Vector2(-24f, -152f), new Vector2(380f, 176f));
            killFeedAtlas = Resources.Load<Texture2D>("UI/KillFeedWeapons");
            ResizeKillFeed(KillFeedCapacity);
        }

        void ResizeKillFeed(int capacity)
        {
            for (int i = killRows.Count; i < capacity; i++)
            {
                var panel = Panel(killFeed, "KillRow" + i, Vector2.one, new Vector2(0f, -36f * i),
                    new Vector2(250f, 32f), new Color(.035f, .051f, .063f, .90f));
                var row = new KillRow
                {
                    Panel = panel,
                    Attacker = Label(panel, "Attacker", LeftMiddle, Vector2.zero, new Vector2(125f, 32f), 17, Paper),
                    Victim = Label(panel, "Victim", LeftMiddle, Vector2.zero, new Vector2(125f, 32f), 17, Paper),
                    Weapon = Label(panel, "Weapon", LeftMiddle, Vector2.zero, new Vector2(34f, 32f), 15, Paper),
                    Icon = Box(panel, "WeaponIcon", LeftMiddle, Vector2.zero, new Vector2(38f, 19f))
                        .gameObject.AddComponent<RawImage>()
                };
                row.Icon.texture = killFeedAtlas;
                row.Icon.color = Paper;
                row.Icon.raycastTarget = false;
                row.Attacker.fontStyle = row.Victim.fontStyle = FontStyles.Bold;
                row.Attacker.overflowMode = row.Victim.overflowMode = TextOverflowModes.Ellipsis;
                panel.gameObject.SetActive(false);
                killRows.Add(row);
            }
            for (int i = killRows.Count - 1; i >= capacity; i--)
            {
                killRows[i].Panel.SetParent(null, false);
                Destroy(killRows[i].Panel.gameObject);
                killRows.RemoveAt(i);
            }
            killFeed.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 36f * capacity - 4f);
        }

        internal void ShowKill(CrewKill kill, bool attackerFriendly, bool victimFriendly)
        {
            bool teamKill = attackerFriendly == victimFriendly;
            PushKillFeed(new KillEntry
            {
                Attacker = CrewName(kill.Attacker, attackerFriendly, teamKill), Victim = CrewName(kill.Victim, victimFriendly, teamKill),
                AttackerColor = attackerFriendly ? FriendlyName : EnemyName,
                VictimColor = victimFriendly ? FriendlyName : EnemyName,
                TeamKill = teamKill,
                Weapon = kill.Weapon, Expires = Time.time + KillFeedSeconds
            });
        }

        internal void ShowSuicide(CrewDamageTarget member)
        {
            PushKillFeed(new KillEntry
            {
                Attacker = CrewName(member, true), AttackerColor = FriendlyName,
                Weapon = CrewKillWeapon.Suicide, Expires = Time.time + KillFeedSeconds
            });
        }

        public void ShowShipSunk(NavalShip vessel)
        {
            if (!vessel) return;
            PushKillFeed(new KillEntry
            {
                Attacker = vessel.IsPirate ? "己方" : "敌方",
                AttackerColor = vessel.IsPirate ? FriendlyName : EnemyName,
                Victim = vessel.name,
                VictimColor = Paper,
                ShipSunk = true,
                Expires = Time.time + KillFeedSeconds
            });
        }

        void PushKillFeed(KillEntry entry)
        {
            if (recentKills.Count == killRows.Count)
            {
                // Crew going overboard together must not displace a recent sinking announcement.
                int oldestCrew = recentKills.FindLastIndex(item => !item.ShipSunk);
                recentKills.RemoveAt(oldestCrew >= 0 ? oldestCrew : recentKills.Count - 1);
            }
            recentKills.Insert(0, entry);
            for (int i = 0; i < recentKills.Count; i++) DrawKill(killRows[i], recentKills[i]);
        }

        string CrewName(CrewDamageTarget member, bool friendly, bool teamKill = false)
        {
            string name = game.CrewDisplayName(member);
            if (member == game.Crew || member is CombatDummy) return name;
            string side = friendly ? "海盗" : "海军";
            if (teamKill && game.IsFleetBattle && member.AllegianceShip)
                return side + member.AllegianceShip.FleetNumber + "号·" + name;
            return side + name;
        }

        static void DrawKill(KillRow row, KillEntry entry)
        {
            row.Panel.gameObject.SetActive(true);
            row.Attacker.text = entry.Attacker;
            row.Attacker.color = entry.AttackerColor;
            bool suicide = entry.Weapon == CrewKillWeapon.Suicide;
            row.Victim.text = entry.Victim ?? "";
            row.Victim.color = entry.VictimColor;
            row.Icon.enabled = !entry.ShipSunk && !suicide;
            float x = 11f;
            float nameWidth = entry.TeamKill ? 220f : 180f;
            x += PlaceName(row.Attacker, x, nameWidth) + 12f;
            if (entry.ShipSunk || suicide)
            {
                if (entry.ShipSunk) x += PlaceName(row.Victim, x, 230f) + 10f;
                row.Weapon.text = entry.ShipSunk ? "沉没" : "自杀";
                row.Weapon.color = Danger;
                x += PlaceName(row.Weapon, x) + 11f;
            }
            else
            {
                var (weaponName, spriteColumn) = entry.Weapon switch
                {
                    CrewKillWeapon.Pistol => ("手枪", 0),
                    CrewKillWeapon.Cutlass => ("砍刀", 1),
                    CrewKillWeapon.Cannon => ("舷炮", 2),
                    _ => throw new System.ArgumentOutOfRangeException(nameof(entry.Weapon))
                };
                row.Weapon.text = entry.TeamKill ? weaponName + "误杀" : weaponName;
                row.Weapon.color = entry.TeamKill ? Danger : Paper;
                row.Icon.uvRect = new Rect(spriteColumn / 3f, 0f, 1f / 3f, 1f);
                row.Icon.rectTransform.anchoredPosition = new Vector2(x, 0f);
                x += row.Icon.rectTransform.sizeDelta.x + 3f;
                x += PlaceName(row.Weapon, x) + 10f;
                x += PlaceName(row.Victim, x, nameWidth) + 11f;
            }
            row.Panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, x);
        }

        static float PlaceName(TMP_Text label, float x, float maximum = 125f)
        {
            float width = Mathf.Min(maximum, Mathf.Ceil(label.preferredWidth) + 3f);
            label.rectTransform.anchoredPosition = new Vector2(x, 0f);
            label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            return width;
        }

        void ExpireKills()
        {
            while (recentKills.Count > 0 && recentKills[recentKills.Count - 1].Expires <= Time.time)
            {
                int last = recentKills.Count - 1;
                killRows[last].Panel.gameObject.SetActive(false);
                recentKills.RemoveAt(last);
            }
        }

        void ResetKillFeed()
        {
            ResizeKillFeed(game.IsFleetBattle ? FleetFeedCapacity : KillFeedCapacity);
            recentKills.Clear();
            foreach (var row in killRows) row.Panel.gameObject.SetActive(false);
        }

    }
}

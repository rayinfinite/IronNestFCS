using System.Linq;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace IronNestFCS.Logic;

public class UnitEntry
{
    public string Name = "";
    public Vector3 WorldPos;
    public bool IsAlive;
    public EntityLocation? Location;
    public string MapCoord = "";  // 地图网格坐标，如 "A1 0:0"
    public bool IsArmed;          // Fortification / Tank → 需要穿甲弹
}

public class TacticalRadar
{
    private const int RoleAlly = 2;
    private const int RoleEnemy = 1;
    private const int RoleReference = 33554432;
    private const int RoleArtillery = 32768;
    private const int RoleFortification = 65536;
    private const int RoleTarget = 32;

    private readonly FSC fcs;

    private readonly List<UnitEntry> units = new();
    private readonly List<UnitEntry> friendlyUnits = new();
    private readonly Dictionary<IntPtr, int> markerAssignments = new(); // EntityLocation.Pointer → marker slot
    private const int MaxMarkers = 4;
    private float lastScanTime;
    private const float ScanInterval = 3f;

    public bool AutoPlaceMarkers { get; set; } = true;

    public TacticalRadar(FSC fcs) => this.fcs = fcs;

    public IReadOnlyList<UnitEntry> Units => units;
    public IReadOnlyList<UnitEntry> FriendlyUnits => friendlyUnits;

    public List<UnitEntry> AliveUnits => units.Where(u => u.IsAlive).OrderByDescending(u => GetPriority(u.Location)).ToList();
    public List<UnitEntry> AliveFriendlies => friendlyUnits.Where(u => u.IsAlive).ToList();

    public void Update() {
        if (Time.time - lastScanTime > ScanInterval) {
            ScanForUnits();
            lastScanTime = Time.time;
        }
    }

    private void ScanForUnits() {
        try { ScanForUnitsInternal(); }
        catch (Exception ex) { MelonLogger.Error($"[Radar] Scan crashed: {ex}"); }
    }

    private void ScanForUnitsInternal() {
        units.Clear();
        friendlyUnits.Clear();

        var fireMissionRoot = GameObject.Find("Fire Mission Root")?.transform;
        if (fireMissionRoot != null) {
            for (int i = 0; i < fireMissionRoot.childCount; i++) {
                var child = fireMissionRoot.GetChild(i);
                var loc = child.GetComponent<EntityLocation>();
                if (loc == null) continue;

                var (_, roleVal, isHostile) = ClassifyEntity(loc);
                bool isAlive = IsUnitAlive(loc, child.gameObject);

                if (isHostile) {
                    units.Add(new UnitEntry { Name = child.name, WorldPos = child.position, IsAlive = isAlive, Location = loc, MapCoord = fcs.MapTable.ConvertWorldToGrid(child.position), IsArmed = IsArmored(loc) });
                }
                else if (IsFriendlyRole(roleVal) && isAlive) {
                    friendlyUnits.Add(new UnitEntry { Name = child.name, WorldPos = child.position, IsAlive = isAlive, Location = loc });
                }
            }
        }

        // Fallback name-based scan for entities outside FireMissionRoot
        foreach (var obj in GameObject.FindObjectsOfType<GameObject>()) {
            if (obj == null || obj.transform == null) continue;
            var n = obj.name;
            if (!n.StartsWith("Enemy") && !n.Contains("Tgt_") && !n.Contains("Target_")) continue;

            var loc = obj.GetComponent<EntityLocation>();
            if (loc == null) continue;

            var (_, _, isHostile) = ClassifyEntity(loc);
            if (!isHostile) continue;
            if (units.Exists(u => u.Location == loc)) continue;

            units.Add(new UnitEntry {
                Name = n,
                WorldPos = obj.transform.position,
                IsAlive = IsUnitAlive(loc, obj),
                Location = loc,
                MapCoord = fcs.MapTable.ConvertWorldToGrid(obj.transform.position),
                IsArmed = IsArmored(loc)
            });
        }

        if (!AutoPlaceMarkers) return;

        // 清理已死亡单位的槽位
        var alivePtrs = new HashSet<IntPtr>(units.Where(u => u.IsAlive && u.Location != null).Select(u => u.Location!.Pointer));
        foreach (var key in markerAssignments.Keys.Except(alivePtrs).ToList())
            markerAssignments.Remove(key);

        // 给新目标分配最小空槽（高优先级优先）
        var alive = units.Where(u => u.IsAlive && u.Location != null).OrderByDescending(u => GetPriority(u.Location)).ToList();
        foreach (var unit in alive) {
            var ptr = unit.Location!.Pointer;
            if (markerAssignments.ContainsKey(ptr)) continue;
            for (int slot = 1; slot <= MaxMarkers; slot++) {
                if (!markerAssignments.Values.Contains(slot)) {
                    markerAssignments[ptr] = slot;
                    break;
                }
            }
        }

        // 全部复位到默认位置
        for (int i = 1; i <= MaxMarkers; i++)
            fcs.MapTable.ResetMarker(i);

        fcs.MapTable.UpdateTurretMarker();

        // 按分配放置
        foreach (var unit in alive) {
            if (markerAssignments.TryGetValue(unit.Location!.Pointer, out int slot))
                fcs.MapTable.SetMarkerWorldPos(slot, unit.WorldPos);
        }
    }

    private static bool IsFriendlyRole(int roleVal) {
        return roleVal >= 0
            && (roleVal & RoleAlly) != 0
            && (roleVal & RoleEnemy) == 0
            && (roleVal & RoleReference) == 0;
    }

    private static bool IsArmored(EntityLocation loc) {
        try {
            var entity = loc.Entity;
            if (entity == null) return false;
            int roleVal = (int)entity.Role;
            return roleVal >= 0 && (roleVal & RoleFortification) != 0;
        } catch { return false; }
    }

    /// <returns>(icon, roleVal, isHostile)</returns>
    private static (string icon, int roleVal, bool isHostile) ClassifyEntity(EntityLocation loc) {
        try {
            var entity = loc.Entity;
            if (entity == null) return ("?", -1, false);

            string icon = entity.Icon ?? "?";
            int roleVal = (int)entity.Role;

            if (roleVal >= 0) {
                if ((roleVal & RoleReference) != 0) return (icon, roleVal, false);
                if ((roleVal & RoleAlly) != 0 && (roleVal & RoleEnemy) == 0) return (icon, roleVal, false);
                if ((roleVal & RoleEnemy) != 0) return (icon, roleVal, true);
            }

            if (icon != "?") {
                var il = icon.ToLower();
                if (il.Contains("enemy")) return (icon, roleVal, true);
                if (il.Contains("frendly") || il.Contains("friendly")) return (icon, roleVal, false);
            }
        }
        catch { }

        // Name-based fallback
        var name = loc.name.ToLower();
        if (name.Contains("enemy") || name.Contains("hostile") || name.Contains("artillery") || name.Contains("fdc") || name.Contains("target"))
            return ("?", -1, true);
        if (name.Contains("friendly") || name.Contains("ally") || name.Contains("civilian") || name.Contains("police") || name.Contains("hospital"))
            return ("?", -1, false);

        return ("?", -1, false);
    }

    private static bool IsUnitAlive(EntityLocation loc, GameObject go) {
        if (!go.activeInHierarchy) return false;
        try {
            var entity = loc.Entity;
            if (entity == null) return go.activeSelf;
            return entity.IsAlive;
        } catch { }
        return go.activeSelf;
    }

    private static int GetPriority(EntityLocation? loc) {
        // P5: IronNest/FDC — 最高优先
        // P4: 炮兵/火车头
        // P3: 3星及以上
        // P2: 装甲/1星及以上
        // P1: 普通敌对/未知
        // P0: 友方（不应出现）
        if (loc == null) return 1;
        try {
            var entity = loc.Entity;
            if (entity == null) return 1;

            int roleVal = (int)entity.Role;
            int stars = entity.Stars;

            if (roleVal >= 0) {
                if ((roleVal & RoleAlly) != 0) return 0;

                // P5: IronNest / FDC — 最高优先
                bool isIronNest = loc.name.IndexOf("IronNest", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isFdc = loc.name.IndexOf("fdc", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isIronNest || isFdc) return 5;

                // P4: 敌方炮兵
                if ((roleVal & RoleArtillery) != 0) return 4;

                // P4: 火车头 cara（梯队只需标记车头）
                bool isTrainLead = loc.name.StartsWith("cara", StringComparison.OrdinalIgnoreCase);
                if (isTrainLead) return 4;

                // P3: 3 星及以上
                if (stars >= 3) return 3;

                // P2: 装甲 / 1 星及以上
                if ((roleVal & RoleEnemy) != 0 || (roleVal & RoleTarget) != 0) {
                    bool armored = (roleVal & RoleFortification) != 0;
                    if (armored || stars >= 1) return 2;
                    return 1;
                }
            }
        }
        catch { }
        return 0;
    }
}

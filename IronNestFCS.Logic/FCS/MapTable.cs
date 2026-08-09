using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace IronNestFCS.Logic.FCS;

public class MapTable {
    private Transform? turret;
    private Transform? turretLocation;   // 3D 场景中炮塔的实际位置（TurretLocation）
    private Dictionary<int, Transform> artilleries;
    private Dictionary<int, Transform> reconMarkers;
    private Dictionary<int, Vector3> defaultArtilleryPos = new();
    private Dictionary<int, Vector3> defaultReconPos = new();
    private Transform? fireMissionRoot;
    private FireMission? fireMission;
    private Transform? mapSurface;

    public bool TryBind() {
        artilleries = new Dictionary<int, Transform>();
        reconMarkers = new Dictionary<int, Transform>();
        var turretObject = GameObject.Find("Player Turret Piece");
        if (turretObject == null) {
            MelonLogger.Warning("[FCS] 未找到 Player Turret Piece，当前场景尚未就绪");
            return false;
        }

        var mapObject = GameObject.Find("Draggable Surface");
        if (mapObject == null) {
            MelonLogger.Warning("[FCS] 未找到 Draggable Surface，当前场景尚未就绪");
            return false;
        }

        turret = turretObject.transform;
        mapSurface = mapObject.transform;

        // 找 3D 炮塔实际位置
        var turretLocObj = GameObject.Find("TurretLocation");
        if (turretLocObj != null) turretLocation = turretLocObj.transform;

        var map = mapObject.transform;
        for (var i = 0; i < map.childCount; ++i) {
            var t = map.GetChild(i);
            if (!t.name.StartsWith("MapToken_Artillery")) continue;
            var tmp = t.GetComponentInChildren<Il2CppTMPro.TextMeshPro>();
            if (tmp == null) continue;
            if (!int.TryParse(tmp.text, out var id)) continue;
            artilleries.Add(id, t);
        }
        for (var i = 0; i < map.childCount; ++i) {
            var t = map.GetChild(i);
            if (!t.name.StartsWith("MapToken_Recon")) continue;
            var tmp = t.GetComponentInChildren<Il2CppTMPro.TextMeshPro>();
            if (tmp == null) continue;
            if (!int.TryParse(tmp.text, out var id)) continue;
            reconMarkers.Add(id, t);
        }

        // 只在首次绑定时记录标记的默认位置，避免后续重载（F9）把已被移动过的位置当默认值覆盖
        if (defaultArtilleryPos.Count == 0){
            foreach (var kv in artilleries)
                defaultArtilleryPos[kv.Key] = kv.Value.localPosition;
        }
        if (defaultReconPos.Count == 0) {
            foreach (var kv in reconMarkers)
                defaultReconPos[kv.Key] = kv.Value.localPosition;
        }

        MelonLogger.Msg($"[FCS] 绑定完成: Turret={turret}, Turret3D={turretLocation != null}, Artilleries={artilleries.Count}, Recon={reconMarkers.Count}, IDs=[{string.Join(", ", artilleries.Keys)}]");

        var fireMissionObject = GameObject.Find("Fire Mission Root");
        if (fireMissionObject == null) {
            MelonLogger.Warning("[FCS] 未找到 Fire Mission Root，当前场景尚未就绪");
            return false;
        }

        fireMissionRoot = fireMissionObject.transform;
        fireMission = fireMissionRoot.GetComponent<FireMission>();
        return fireMission != null;
    }

    public void SetMarkerWorldPos(int index, Vector3 worldPos) {
        if (!artilleries.TryGetValue(index, out var marker)) return;
        if (mapSurface == null) return;
        var local = mapSurface.InverseTransformPoint(worldPos);
        local.z = marker.localPosition.z;
        marker.localPosition = local;
    }

    public void SetReconWorldPos(int index, Vector3 worldPos) {
        if (!reconMarkers.TryGetValue(index, out var marker)) return;
        if (mapSurface == null) return;
        var local = mapSurface.InverseTransformPoint(worldPos);
        local.z = marker.localPosition.z;
        marker.localPosition = local;
    }

    public void ResetMarker(int index) {
        if (artilleries.TryGetValue(index, out var marker) && defaultArtilleryPos.TryGetValue(index, out var def))
            marker.localPosition = def;
    }

    public void ResetReconMarker(int index) {
        if (reconMarkers.TryGetValue(index, out var marker) && defaultReconPos.TryGetValue(index, out var def))
            marker.localPosition = def;
    }

    /// <summary>将炮塔自身标记放到 3D 炮塔实际世界位置。</summary>
    public void UpdateTurretMarker() {
        if (turretLocation == null || turret == null || mapSurface == null) return;
        var local = mapSurface.InverseTransformPoint(turretLocation.position);
        local.z = turret.localPosition.z;
        turret.localPosition = local;
    }

    /// <summary>将 3D 世界坐标转换为地图网格坐标字符串（如 "A1 0:0"）。</summary>
    public string ConvertWorldToGrid(Vector3 worldPos) {
        if (mapSurface == null) return "?";
        var local = mapSurface.InverseTransformPoint(worldPos);
        var gridPos = local * 3.8164f + new Vector3(10.016f, 5.235f, 0f);
        return FcsWindow.ConvertPosition(gridPos);
    }

    public ArtilleryTask? GetMarkTarget(int index) {
        if (turret == null) {
            MelonLogger.Error("[FCS] GetMarkTarget: turret unbound");
            return null;
        }

        if (index > artilleries.Count) {
            MelonLogger.Error($"[FCS] GetMarkTarget: index {index} out of range, artillery count: {artilleries.Count}");
            return null;
        }

        var target = artilleries[index].localPosition - turret.localPosition;
        var dist = target.magnitude * 3.8164f;
        var angle = Vector3.SignedAngle(target, Vector3.up, Vector3.forward);
        if (angle < 0) angle += 360;
        var task = new ArtilleryTask {
            angel = angle,
            distance = dist,
            position = artilleries[index].localPosition * 3.8164f + new Vector3(10.016f, 5.235f, 0f)
        };
        return task;
    }

    public List<EntityLocation> GetAllFireMissionEntities() {
        List<EntityLocation> res = new();
        if (fireMissionRoot == null) {
            return res;
        }

        for (var i = 0; i < fireMissionRoot.childCount; ++i) {
            var m = fireMissionRoot.GetChild(i).GetComponent<EntityLocation>();
            if (m != null) res.Add(m);
        }
        return res;
    }
    
}

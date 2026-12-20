#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using GameClient.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Isometric.EditorTools
{
    /// <summary>
    /// Công cụ kiểm tra & sửa tự động các lỗi OOB (Out-of-Bounds), Collider, Spawn Points,
    /// Weapon Prefabs và Missing Script / Null Reference trong Scene gameplay đang mở.
    /// Menu: Tools/Diagnostics/Validate Gameplay & Bounds
    /// </summary>
    public static class GameplayBoundsAuditTool
    {
        [MenuItem("Tools/Diagnostics/Validate Gameplay & Bounds")]
        public static void ValidateActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid())
            {
                Debug.LogError("[GameplayBoundsAudit] Không có Scene hợp lệ đang mở.");
                return;
            }

            var sb = new StringBuilder();
            int errorCount = 0;
            int warnCount = 0;

            sb.AppendLine($"========== GAMEPLAY & BOUNDS AUDIT: {scene.name} ==========");

            // 1. Kiểm tra MapSafetyBounds
            MapSafetyBounds safety = UnityEngine.Object.FindFirstObjectByType<MapSafetyBounds>();
            if (safety == null)
            {
                warnCount++;
                sb.AppendLine("[WARN] Scene chưa gắn MapSafetyBounds sẵn (runtime Controller.Start sẽ tự tạo AutoGuard, nên gắn cứng trong Scene để kiểm soát Bounds chính xác).");
            }
            else
            {
                bool boundsValid = MapSafetyBounds.IsFinite(safety.playableBounds.center) &&
                                   MapSafetyBounds.IsFinite(safety.playableBounds.size) &&
                                   safety.playableBounds.size.x >= 10f &&
                                   safety.playableBounds.size.z >= 10f;
                if (!boundsValid)
                {
                    errorCount++;
                    sb.AppendLine($"[ERROR] MapSafetyBounds '{safety.name}' có playableBounds bất hợp lệ: {safety.playableBounds}");
                }
                else
                {
                    sb.AppendLine($"[OK] MapSafetyBounds: center={safety.playableBounds.center}, size={safety.playableBounds.size}, killFloorY={safety.killFloorY:F1}");
                }
            }

            // 2. Kiểm tra Spawn Points (chạm sàn + nằm trong playableBounds + đủ Red/Blue cho 2v2)
            SpawnPointMarker[] markers = UnityEngine.Object.FindObjectsByType<SpawnPointMarker>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            GetHit localGetHit = UnityEngine.Object.FindFirstObjectByType<GetHit>();
            int checkedSpawns = 0;
            var redSpawns = new List<Vector3>();
            var blueSpawns = new List<Vector3>();
            int soloSpawns = 0;

            for (int i = 0; i < markers.Length; i++)
            {
                SpawnPointMarker m = markers[i];
                if (m == null) continue;
                checkedSpawns++;
                if (m.team == SpawnPointMarker.SpawnTeam.Red) redSpawns.Add(m.transform.position);
                else if (m.team == SpawnPointMarker.SpawnTeam.Blue) blueSpawns.Add(m.transform.position);
                else soloSpawns++;
                ValidateSingleSpawnPoint(m.name, m.transform.position, safety, sb, ref errorCount, ref warnCount);
            }

            if (UnityEngine.Object.FindFirstObjectByType<MatchGameplayBridge>() != null)
            {
                if (redSpawns.Count < 2 || blueSpawns.Count < 2)
                {
                    errorCount++;
                    sb.AppendLine($"[ERROR] Scene PvP thiếu điểm Spawn cho 2v2: Red={redSpawns.Count}, Blue={blueSpawns.Count} (cần tối thiểu 2 Red & 2 Blue).");
                }
                else
                {
                    float minTeamDist = float.MaxValue;
                    for (int r = 0; r < redSpawns.Count; r++)
                        for (int b = 0; b < blueSpawns.Count; b++)
                            minTeamDist = Mathf.Min(minTeamDist, Vector3.Distance(redSpawns[r], blueSpawns[b]));

                    if (minTeamDist < 20f)
                    {
                        warnCount++;
                        sb.AppendLine($"[WARN] Khoảng cách gần nhất giữa Spawn Red và Blue hơi gần ({minTeamDist:F1}m < 20m).");
                    }
                    else
                    {
                        sb.AppendLine($"[OK] 2v2 Spawns sẵn sàng: Solo={soloSpawns}, Red={redSpawns.Count}, Blue={blueSpawns.Count}, min(Red-Blue)={minTeamDist:F1}m.");
                    }
                }
            }

            if (localGetHit != null && localGetHit.spawnPoint != null)
            {
                checkedSpawns++;
                ValidateSingleSpawnPoint("GetHit.spawnPoint(" + localGetHit.spawnPoint.name + ")", localGetHit.spawnPoint.position, safety, sb, ref errorCount, ref warnCount);
            }

            if (checkedSpawns == 0)
            {
                warnCount++;
                sb.AppendLine("[WARN] Không tìm thấy SpawnPointMarker hoặc GetHit.spawnPoint trong Scene.");
            }
            else
            {
                sb.AppendLine($"[INFO] Đã kiểm tra {checkedSpawns} điểm Spawn.");
            }

            // 3. Quét MeshCollider bật sai convex = true trên tường/sàn/kiến trúc map
            MeshCollider[] meshCols = UnityEngine.Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int badConvexCount = 0;
            for (int i = 0; i < meshCols.Length; i++)
            {
                MeshCollider mc = meshCols[i];
                if (mc == null || !mc.enabled) continue;
                if (mc.convex && !mc.isTrigger)
                {
                    // Dynamic non-kinematic Rigidbody bắt buộc dùng convex; static/kinematic tường/sàn KHÔNG được bật convex
                    Rigidbody attachedRb = mc.GetComponentInParent<Rigidbody>();
                    bool isDynamicRb = attachedRb != null && !attachedRb.isKinematic;
                    if (!isDynamicRb)
                    {
                        badConvexCount++;
                        errorCount++;
                        sb.AppendLine($"[ERROR] MeshCollider convex=true sai trên kiến trúc tĩnh: '{GetHierarchyPath(mc.transform)}' (Layer={LayerMask.LayerToName(mc.gameObject.layer)})");
                    }
                }
            }
            if (badConvexCount == 0)
                sb.AppendLine($"[OK] 0 MeshCollider kiến trúc tĩnh bị bật sai convex=true (đã quét {meshCols.Length} MeshCollider).");

            // 4. Kiểm tra Collider vật lý trên Weapon Prefabs & FloatingWeaponController
            ValidateWeaponPrefabsAndSceneWeapons(sb, ref errorCount, ref warnCount);

            // 5. Kiểm tra Player Rigidbody & Bullet Prefabs
            ValidatePlayerAndBullets(sb, ref errorCount, ref warnCount);

            // 6. Kiểm tra Missing Scripts & Null References trên các gameplay controller
            ValidateMissingScriptsAndReferences(scene, sb, ref errorCount, ref warnCount);

            sb.AppendLine($"========== KẾT QUẢ: {errorCount} ERROR(S), {warnCount} WARNING(S) ==========");

            if (errorCount > 0)
                Debug.LogError(sb.ToString());
            else if (warnCount > 0)
                Debug.LogWarning(sb.ToString());
            else
                Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Diagnostics/Auto-Fix Gameplay Bounds & Colliders")]
        public static void AutoFixActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid())
                return;

            int fixes = 0;

            // 1. Tắt convex trên MeshCollider tĩnh không phải trigger
            MeshCollider[] meshCols = UnityEngine.Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < meshCols.Length; i++)
            {
                MeshCollider mc = meshCols[i];
                if (mc == null || !mc.enabled || !mc.convex || mc.isTrigger) continue;
                Rigidbody rb = mc.GetComponentInParent<Rigidbody>();
                if (rb == null || rb.isKinematic)
                {
                    Undo.RecordObject(mc, "Disable convex on static MeshCollider");
                    mc.convex = false;
                    fixes++;
                }
            }

            // 2. Đảm bảo Player Rigidbody có FreezeRotation + ContinuousDynamic + Interpolate
            Controller player = UnityEngine.Object.FindFirstObjectByType<Controller>();
            if (player != null && player.TryGetComponent<Rigidbody>(out var playerRb))
            {
                if (playerRb.constraints != RigidbodyConstraints.FreezeRotation ||
                    playerRb.collisionDetectionMode != CollisionDetectionMode.ContinuousDynamic ||
                    playerRb.interpolation != RigidbodyInterpolation.Interpolate)
                {
                    Undo.RecordObject(playerRb, "Harden Player Rigidbody");
                    playerRb.constraints = RigidbodyConstraints.FreezeRotation;
                    playerRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    playerRb.interpolation = RigidbodyInterpolation.Interpolate;
                    fixes++;
                }
            }

            // 3. Tắt collider lạ trên FloatingWeaponController trong Scene
            FloatingWeaponController[] fws = UnityEngine.Object.FindObjectsByType<FloatingWeaponController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < fws.Length; i++)
            {
                if (fws[i] == null) continue;
                Collider[] cols = fws[i].GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null && (cols[c].enabled || !cols[c].isTrigger))
                    {
                        Undo.RecordObject(cols[c], "Disable weapon collider");
                        cols[c].enabled = false;
                        cols[c].isTrigger = true;
                        fixes++;
                    }
                }
            }

            // 4. Đảm bảo Scene có MapSafetyBounds
            MapSafetyBounds safety = UnityEngine.Object.FindFirstObjectByType<MapSafetyBounds>();
            if (safety == null && player != null)
            {
                var go = new GameObject("MapSafetyBounds");
                Undo.RegisterCreatedObjectUndo(go, "Create MapSafetyBounds");
                safety = go.AddComponent<MapSafetyBounds>();
                safety.AutoConfigureFromSceneGeometry(player);
                fixes++;
            }

            if (fixes > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log($"[GameplayBoundsAudit] Đã tự động sửa {fixes} vấn đề trong Scene '{scene.name}'. Hãy bấm Ctrl+S để lưu Scene.");
            }
            else
            {
                Debug.Log($"[GameplayBoundsAudit] Scene '{scene.name}' không cần auto-fix thêm.");
            }

            ValidateActiveScene();
        }

        private static void ValidateSingleSpawnPoint(
            string label,
            Vector3 pos,
            MapSafetyBounds safety,
            StringBuilder sb,
            ref int errorCount,
            ref int warnCount)
        {
            if (!MapSafetyBounds.IsFinite(pos))
            {
                errorCount++;
                sb.AppendLine($"[ERROR] Spawn '{label}' có tọa độ NaN/Infinity!");
                return;
            }

            if (safety != null && !safety.IsWithinPlayableBounds(pos))
            {
                errorCount++;
                sb.AppendLine($"[ERROR] Spawn '{label}' ({pos}) nằm NGOÀI playableBounds ({safety.playableBounds})!");
            }

            int boundaryLayer = LayerMask.NameToLayer("MapBoundary");
            Vector3 probeOrigin = pos + Vector3.up * 6f;
            RaycastHit[] hits = Physics.RaycastAll(probeOrigin, Vector3.down, 25f, ~0, QueryTriggerInteraction.Ignore);
            bool foundFloor = false;
            float bestDiff = float.MaxValue;
            float floorY = 0f;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (c == null) continue;
                if (boundaryLayer >= 0 && c.gameObject.layer == boundaryLayer) continue;
                if (string.Equals(c.gameObject.name, "CeilingWall", StringComparison.OrdinalIgnoreCase)) continue;
                if (c.GetComponentInParent<Controller>() != null || c.GetComponentInParent<RemotePlayerIdentity>() != null || c.GetComponentInParent<EnemyController>() != null)
                    continue;
                if (Vector3.Angle(hits[i].normal, Vector3.up) > 35f) continue;

                float diff = Mathf.Abs(hits[i].point.y - pos.y);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    floorY = hits[i].point.y;
                    foundFloor = true;
                }
            }

            if (!foundFloor)
            {
                errorCount++;
                sb.AppendLine($"[ERROR] Spawn '{label}' ({pos}) KHÔNG có mặt sàn có Collider phía dưới!");
            }
            else if (pos.y < floorY - 0.25f)
            {
                errorCount++;
                sb.AppendLine($"[ERROR] Spawn '{label}' (Y={pos.y:F2}) đang CHÌM dưới mặt sàn (floorY={floorY:F2})!");
            }
            else if (pos.y > floorY + 6.0f)
            {
                warnCount++;
                sb.AppendLine($"[WARN] Spawn '{label}' (Y={pos.y:F2}) cao hơn sàn {pos.y - floorY:F2}m (floorY={floorY:F2}).");
            }
        }

        private static void ValidateWeaponPrefabsAndSceneWeapons(StringBuilder sb, ref int errorCount, ref int warnCount)
        {
            string[] weaponGuids = AssetDatabase.FindAssets("t:WeaponData");
            int checkedPrefabs = 0;
            int weaponColErrors = 0;

            for (int i = 0; i < weaponGuids.Length; i++)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(weaponGuids[i]);
                WeaponData wd = AssetDatabase.LoadAssetAtPath<WeaponData>(assetPath);
                if (wd == null || wd.weaponPrefab == null) continue;

                checkedPrefabs++;
                Collider[] cols = wd.weaponPrefab.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null && cols[c].enabled && !cols[c].isTrigger)
                    {
                        weaponColErrors++;
                        errorCount++;
                        sb.AppendLine($"[ERROR] WeaponData '{wd.weaponName}' prefab '{wd.weaponPrefab.name}' có Collider vật lý đang bật trên '{cols[c].name}'!");
                    }
                }
            }

            FloatingWeaponController[] sceneWeapons = UnityEngine.Object.FindObjectsByType<FloatingWeaponController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < sceneWeapons.Length; i++)
            {
                if (sceneWeapons[i] == null) continue;
                Collider[] cols = sceneWeapons[i].GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null && cols[c].enabled && !cols[c].isTrigger)
                    {
                        weaponColErrors++;
                        errorCount++;
                        sb.AppendLine($"[ERROR] Weapon trong Scene '{GetHierarchyPath(cols[c].transform)}' có Collider vật lý đang bật!");
                    }
                }
            }

            if (weaponColErrors == 0)
                sb.AppendLine($"[OK] 0 Collider vật lý trên vũ khí (đã kiểm tra {checkedPrefabs} WeaponData prefab và {sceneWeapons.Length} weapon trong Scene).");
        }

        private static void ValidatePlayerAndBullets(StringBuilder sb, ref int errorCount, ref int warnCount)
        {
            Controller player = UnityEngine.Object.FindFirstObjectByType<Controller>();
            if (player != null)
            {
                Rigidbody rb = player.GetComponent<Rigidbody>();
                if (rb == null)
                {
                    errorCount++;
                    sb.AppendLine("[ERROR] Player thiếu Rigidbody!");
                }
                else
                {
                    if ((rb.constraints & RigidbodyConstraints.FreezeRotation) != RigidbodyConstraints.FreezeRotation)
                    {
                        warnCount++;
                        sb.AppendLine("[WARN] Player Rigidbody trong Scene chưa bật FreezeRotation X/Y/Z sẵn (Controller.Start sẽ tự bật lúc runtime).");
                    }
                    if (rb.collisionDetectionMode == CollisionDetectionMode.Discrete)
                    {
                        warnCount++;
                        sb.AppendLine("[WARN] Player Rigidbody đang ở Discrete (Controller.Start sẽ đổi sang ContinuousDynamic lúc runtime).");
                    }
                }
            }

            string[] bulletPaths = { "Assets/Prefab/Bullet.prefab", "Assets/Prefab/EnemyBullet.prefab" };
            for (int i = 0; i < bulletPaths.Length; i++)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(bulletPaths[i]);
                if (prefab == null) continue;

                Collider col = prefab.GetComponentInChildren<Collider>(true);
                if (col != null && !col.isTrigger)
                {
                    errorCount++;
                    sb.AppendLine($"[ERROR] Prefab đạn '{bulletPaths[i]}' có Collider KHÔNG phải Trigger (có thể đẩy lùi Player/Bot)!");
                }

                Rigidbody rb = prefab.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic)
                {
                    errorCount++;
                    sb.AppendLine($"[ERROR] Prefab đạn '{bulletPaths[i]}' có Rigidbody isKinematic=false!");
                }
            }
        }

        private static void ValidateMissingScriptsAndReferences(Scene scene, StringBuilder sb, ref int errorCount, ref int warnCount)
        {
            int missingCount = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                Transform[] all = roots[r].GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    int m = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(all[i].gameObject);
                    if (m > 0)
                    {
                        missingCount += m;
                        errorCount += m;
                        sb.AppendLine($"[ERROR] Missing Script ({m}) trên '{GetHierarchyPath(all[i])}'");
                    }
                }
            }

            if (missingCount == 0)
                sb.AppendLine("[OK] 0 Missing Script trong Scene.");

            Shooting shooting = UnityEngine.Object.FindFirstObjectByType<Shooting>();
            if (shooting != null)
            {
                if (shooting.bullet == null) { errorCount++; sb.AppendLine("[ERROR] Shooting.bullet đang null!"); }
                if (shooting.bulletTransform == null) { errorCount++; sb.AppendLine("[ERROR] Shooting.bulletTransform đang null!"); }
                if (shooting.weaponPivot == null) { warnCount++; sb.AppendLine("[WARN] Shooting.weaponPivot đang null."); }
            }

            GetHit gh = UnityEngine.Object.FindFirstObjectByType<GetHit>();
            if (gh != null && gh.healthBar == null)
            {
                warnCount++;
                sb.AppendLine("[WARN] GetHit.healthBar đang null.");
            }

            EnemyController[] bots = UnityEngine.Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < bots.Length; i++)
            {
                if (bots[i] == null) continue;
                NavMeshAgent ag = bots[i].GetComponent<NavMeshAgent>();
                if (ag == null)
                {
                    errorCount++;
                    sb.AppendLine($"[ERROR] Bot '{bots[i].name}' thiếu NavMeshAgent!");
                }
            }
        }

        private static string GetHierarchyPath(Transform t)
        {
            if (t == null) return "<null>";
            var stack = new Stack<string>();
            while (t != null)
            {
                stack.Push(t.name);
                t = t.parent;
            }
            return string.Join("/", stack.ToArray());
        }
    }
}
#endif

using UnityEngine;

/// <summary>
/// Điểm Spawn trực quan trong Scene View (kéo thả & xoay trục Y trong Map1 / Map_DesertArena).
/// </summary>
public class SpawnPointMarker : MonoBehaviour
{
    public enum SpawnTeam
    {
        Solo = 0,
        Red = 1,
        Blue = 2
    }

    [Header("Spawn Identity")]
    public SpawnTeam team = SpawnTeam.Solo;
    public int spawnIndex = 0;

    [Header("Floor Snap & Preview")]
    public bool autoSnapToGround = true;
    public float groundClearance = 0.35f;
    public float gizmoRadius = 1.15f;

    private void OnDrawGizmos()
    {
        DrawSpawnGizmo(false);
    }

    private void OnDrawGizmosSelected()
    {
        DrawSpawnGizmo(true);
    }

    private void DrawSpawnGizmo(bool selected)
    {
        Color baseColor = GetTeamColor();
        Color fillColor = new Color(baseColor.r, baseColor.g, baseColor.b, selected ? 0.45f : 0.22f);
        Color wireColor = selected ? Color.Lerp(baseColor, Color.white, 0.35f) : baseColor;

        Vector3 pos = transform.position;
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        float r = Mathf.Max(0.4f, gizmoRadius);
        float height = r * 2.8f;

        // 1. Vùng đế tròn dưới chân điểm spawn
        Gizmos.color = fillColor;
        Gizmos.DrawSphere(pos + Vector3.up * (r * 0.45f), r * 0.48f);

        Gizmos.color = wireColor;
        DrawCircleXZ(pos + Vector3.up * 0.05f, r, 24);

        // 2. Đường gióng đứng (mô phỏng chiều cao nhân vật & độ cao khỏi sàn)
        Gizmos.DrawLine(pos, pos + Vector3.up * height);
        DrawCircleXZ(pos + Vector3.up * height, r * 0.65f, 18);

        if (Physics.Raycast(pos + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore))
        {
            Gizmos.color = new Color(wireColor.r, wireColor.g, wireColor.b, 0.55f);
            Gizmos.DrawLine(pos, hit.point);
            DrawCircleXZ(hit.point + Vector3.up * 0.03f, r * 0.45f, 12);
        }

        // 3. Mũi tên hướng nhìn (trục Y) rõ ràng để chỉnh hướng quay ban đầu
        Gizmos.color = wireColor;
        Vector3 arrowStart = pos + Vector3.up * (height * 0.52f);
        Vector3 arrowTip = arrowStart + forward * (r * 2.1f);
        Gizmos.DrawLine(arrowStart, arrowTip);

        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        float headLen = r * 0.55f;
        Gizmos.DrawLine(arrowTip, arrowTip - forward * headLen + right * (headLen * 0.6f));
        Gizmos.DrawLine(arrowTip, arrowTip - forward * headLen - right * (headLen * 0.6f));

        if (selected)
        {
            Gizmos.color = new Color(wireColor.r, wireColor.g, wireColor.b, 0.9f);
            Gizmos.DrawWireCube(pos + Vector3.up * (height * 0.5f), new Vector3(r * 1.6f, height, r * 1.6f));
        }
    }

    private Color GetTeamColor()
    {
        switch (team)
        {
            case SpawnTeam.Red:
                return new Color(0.973f, 0.443f, 0.443f, 1f); // #F87171
            case SpawnTeam.Blue:
                return new Color(0.376f, 0.647f, 0.980f, 1f); // #60A5FA
            default:
                return new Color(0.204f, 0.827f, 0.600f, 1f); // #34D399
        }
    }

    private static void DrawCircleXZ(Vector3 center, float radius, int segments)
    {
        float step = Mathf.PI * 2f / segments;
        Vector3 prev = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a = step * i;
            Vector3 next = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
}

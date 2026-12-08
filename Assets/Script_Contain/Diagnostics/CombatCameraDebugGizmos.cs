using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Runtime visual debug overlay & Scene View aim ray gizmos (toggle with F9).
/// Compiled with active logic only in UNITY_EDITOR or DEVELOPMENT_BUILD.
/// </summary>
public class CombatCameraDebugGizmos : MonoBehaviour
{
    [SerializeField] private bool enableDebugOverlay = false;
    [SerializeField] private KeyCode toggleKey = KeyCode.F9;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private Shooting _shooting;
    private CinemachineInputAxisController _axisController;
    private GetHit _getHit;

    private Vector3 _lastImpactPoint;
    private float _lastImpactTime = -999f;
    private bool _lastImpactWasEnemy;
    private bool _lastImpactWasHeadshot;
    private float _lastParallaxError;

    private Vector3 _liveCamOrigin;
    private Vector3 _liveMuzzlePos;
    private Vector3 _liveTargetPoint;
    private float _liveAimDistance;
    private bool _hasLiveAim;

    private GUIStyle _boxStyle;
    private GUIStyle _textStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void BootstrapAfterSceneLoad()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        TryAttachToActiveScene();
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TryAttachToActiveScene();
    }

    private static void TryAttachToActiveScene()
    {
        if (FindFirstObjectByType<CombatCameraDebugGizmos>(FindObjectsInactive.Include) != null)
            return;

        Shooting shooter = FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        if (shooter == null)
            return;

        GameObject host = shooter.transform.root != null ? shooter.transform.root.gameObject : shooter.gameObject;
        host.AddComponent<CombatCameraDebugGizmos>();
    }

    private void OnEnable()
    {
        Bullet.OnBulletImpact += HandleBulletImpact;
        ResolveReferences();
    }

    private void OnDisable()
    {
        Bullet.OnBulletImpact -= HandleBulletImpact;
    }

    private void ResolveReferences()
    {
        if (_shooting == null)
        {
            _shooting = GetComponentInChildren<Shooting>(true);
            if (_shooting == null)
                _shooting = FindFirstObjectByType<Shooting>(FindObjectsInactive.Include);
        }
        if (_axisController == null)
            _axisController = FindFirstObjectByType<CinemachineInputAxisController>(FindObjectsInactive.Include);
        if (_getHit == null && _shooting != null)
            _getHit = _shooting.transform.root.GetComponent<GetHit>();
    }

    private void HandleBulletImpact(Vector3 impactPoint, bool hitEnemy, bool isHeadshot)
    {
        _lastImpactPoint = impactPoint;
        _lastImpactTime = Time.unscaledTime;
        _lastImpactWasEnemy = hitEnemy;
        _lastImpactWasHeadshot = isHeadshot;

        if (_shooting != null)
            _lastParallaxError = Vector3.Distance(impactPoint, _shooting.LastAimTargetPoint);
    }

    private void LateUpdate()
    {
        if (Input.GetKeyDown(toggleKey))
            enableDebugOverlay = !enableDebugOverlay;

        if (!enableDebugOverlay) return;

        ResolveReferences();
        if (_shooting == null) return;

        _hasLiveAim = _shooting.TryComputeCurrentAimPoint(out Ray camRay, out Vector3 targetPoint, out float aimDist);
        if (_hasLiveAim)
        {
            _liveCamOrigin = camRay.origin;
            _liveTargetPoint = targetPoint;
            _liveAimDistance = aimDist;
            _liveMuzzlePos = _shooting.bulletTransform != null ? _shooting.bulletTransform.position : _shooting.transform.position;

            // Green: camera center ray -> targetPoint
            Debug.DrawLine(_liveCamOrigin, _liveTargetPoint, Color.green, 0f, false);
            // Yellow: muzzle -> targetPoint
            Debug.DrawLine(_liveMuzzlePos, _liveTargetPoint, Color.yellow, 0f, false);
        }

        // Red cross at latest real bullet impact for 3 seconds
        if (Time.unscaledTime - _lastImpactTime <= 3f)
            DrawCross(_lastImpactPoint, 0.35f, Color.red);
    }

    private static void DrawCross(Vector3 center, float arm, Color col)
    {
        Debug.DrawLine(center - Vector3.right * arm, center + Vector3.right * arm, col, 0f, false);
        Debug.DrawLine(center - Vector3.up * arm, center + Vector3.up * arm, col, 0f, false);
        Debug.DrawLine(center - Vector3.forward * arm, center + Vector3.forward * arm, col, 0f, false);
    }

    private void OnGUI()
    {
        if (!enableDebugOverlay) return;

        EnsureStyles();
        ResolveReferences();

        Rect rect = new Rect(16f, 140f, 360f, 224f);
        GUI.Box(rect, GUIContent.none, _boxStyle);

        string weaponLabel = "N/A";
        string fireMode = "-";
        string spreadStr = "-";
        string reloadStr = "-";
        string canFireStr = "-";
        string deadStr = "-";
        string bulletSpdStr = "-";
        int ammoCur = 0;
        int ammoRes = 0;

        if (_shooting != null)
        {
            weaponLabel = _shooting.currentWeaponData != null ? _shooting.currentWeaponData.weaponName : _shooting.gameObject.name;
            fireMode = _shooting.isAutomatic ? "AUTO" : "SEMI";
            spreadStr = $"{_shooting.CurrentSpread:F2} deg ({_shooting.baseSpread:F2}..{_shooting.maxSpread:F2})";
            reloadStr = _shooting.isReloading ? "YES" : "NO";
            canFireStr = _shooting.canFire ? "YES" : "NO";
            deadStr = _shooting.IsPlayerDead ? "DEAD" : "ALIVE";
            bulletSpdStr = $"{_shooting.bulletSpeed:F0} u/s";
            ammoCur = _shooting.currentAmmo;
            ammoRes = _shooting.currentReserveAmmo;
        }

        float sens = GameSettingsManager.Instance != null ? GameSettingsManager.Instance.MouseSensitivity : 1f;
        bool invY = GameSettingsManager.Instance != null && GameSettingsManager.Instance.InvertY;
        string axisEnabled = _axisController != null ? (_axisController.enabled ? "ON" : "OFF") : "NULL";
        string aimDistStr = _hasLiveAim ? $"{_liveAimDistance:F1} m" : "N/A";

        string impactStr = (Time.unscaledTime - _lastImpactTime <= 5f)
            ? $"{(_lastImpactWasEnemy ? (_lastImpactWasHeadshot ? "HEADSHOT" : "BODY") : "SURFACE")} | d={_lastParallaxError:F2}m"
            : "None";

        string text =
            $"[F9] COMBAT & CAMERA DEBUG\n" +
            $"Weapon: {weaponLabel} [{fireMode}] ({ammoCur}/{ammoRes})\n" +
            $"Spread: {spreadStr}\n" +
            $"Reloading: {reloadStr} | CanFire: {canFireStr} | State: {deadStr}\n" +
            $"Cursor: {Cursor.lockState} | Visible: {Cursor.visible}\n" +
            $"Cam AxisCtrl: {axisEnabled} | Sens: {sens:F2} | InvY: {invY}\n" +
            $"BulletSpeed: {bulletSpdStr} | AimDist: {aimDistStr}\n" +
            $"Last Hit: {impactStr}";

        GUI.Label(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, rect.height - 20f), text, _textStyle);
    }

    private void EnsureStyles()
    {
        if (_boxStyle == null)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.09f, 0.84f));
            tex.Apply();

            _boxStyle = new GUIStyle(GUI.skin.box);
            _boxStyle.normal.background = tex;
        }

        if (_textStyle == null)
        {
            _textStyle = new GUIStyle(GUI.skin.label);
            _textStyle.fontSize = 13;
            _textStyle.richText = false;
            _textStyle.normal.textColor = new Color(0.88f, 0.96f, 0.90f, 1f);
        }
    }
#endif
}

using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Warm Sunset Glass Leaderboard Modal on MainMenuUI:
/// fetches Top 20 seasonal ratings from ASP.NET Core GET /api/game/leaderboard.
/// </summary>
public class LeaderboardPanelController : MonoBehaviour
{
    [Header("Panel & Labels")]
    [SerializeField] private GameObject panelRoot;
    [SerializeField] private TMP_Text seasonSubtitleText;
    [SerializeField] private TMP_Text statusText;

    [Header("Mode Tabs & Controls")]
    [SerializeField] private Button deathmatchTabButton;
    [SerializeField] private Button tdmTabButton;
    [SerializeField] private Image deathmatchTabBg;
    [SerializeField] private Image tdmTabBg;
    [SerializeField] private Button refreshButton;
    [SerializeField] private Button closeButton;

    [Header("Scroll Table")]
    [SerializeField] private RectTransform rowsContainer;
    [SerializeField] private ScrollRect scrollRect;
    [SerializeField] private GameObject rowTemplate;

    private static readonly Color ColTabActive = new Color(0.965f, 0.580f, 0.463f, 0.92f);
    private static readonly Color ColTabInactive = new Color(1f, 1f, 1f, 0.16f);
    private static readonly Color ColRowLocalBg = new Color(0.965f, 0.580f, 0.463f, 0.24f);
    private static readonly Color ColRowEvenBg = new Color(1f, 1f, 1f, 0.06f);
    private static readonly Color ColRowOddBg = new Color(1f, 1f, 1f, 0.02f);
    private static readonly Color ColCoralText = new Color(0.965f, 0.580f, 0.463f, 1f);
    private static readonly Color ColTextPrimary = Color.white;

    private string _currentMode = "1v1";
    private Coroutine _fetchRoutine;

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

    private void Awake()
    {
        WireButtons();
        UpdateTabLabels();
        if (rowTemplate != null)
            rowTemplate.SetActive(false);
    }

    private void OnEnable()
    {
        WireButtons();
        UpdateTabLabels();
        UpdateTabVisuals();
    }

    private void OnDisable()
    {
        StopActiveFetch();
    }

    private void Update()
    {
        if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
        }
    }

    /// <summary>Mở bảng xếp hạng, đặt lên lớp hiển thị trên cùng và gọi API làm mới dữ liệu Top 20.</summary>
    public void Open()
    {
        if (panelRoot == null)
            panelRoot = gameObject;

        panelRoot.SetActive(true);
        panelRoot.transform.SetAsLastSibling();
        UpdateTabVisuals();
        Refresh();
    }

    public void Close()
    {
        StopActiveFetch();
        if (panelRoot != null)
            panelRoot.SetActive(false);
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>Chuyển chế độ xem bảng xếp hạng giữa "1v1" và "2v2" rồi tải lại danh sách từ GameBackend.</summary>
    public void SelectMode(string mode)
    {
        string next = string.IsNullOrWhiteSpace(mode) ? "1v1" : mode.Trim();
        if (string.Equals(_currentMode, next, StringComparison.OrdinalIgnoreCase) && _fetchRoutine != null)
            return;

        _currentMode = next;
        UpdateTabVisuals();
        Refresh();
    }

    public void Refresh()
    {
        if (!gameObject.activeInHierarchy)
            return;

        StopActiveFetch();
        _fetchRoutine = StartCoroutine(FetchLeaderboardRoutine(_currentMode));
    }

    private void WireButtons()
    {
        if (deathmatchTabButton != null)
        {
            deathmatchTabButton.onClick.RemoveListener(HandleSelectDeathmatch);
            deathmatchTabButton.onClick.AddListener(HandleSelectDeathmatch);
        }

        if (tdmTabButton != null)
        {
            tdmTabButton.onClick.RemoveListener(HandleSelectTdm);
            tdmTabButton.onClick.AddListener(HandleSelectTdm);
        }

        if (refreshButton != null)
        {
            refreshButton.onClick.RemoveListener(Refresh);
            refreshButton.onClick.AddListener(Refresh);
        }

        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
            closeButton.onClick.AddListener(Close);
        }
    }

    private void HandleSelectDeathmatch() => SelectMode("1v1");
    private void HandleSelectTdm() => SelectMode("2v2");

    private void UpdateTabLabels()
    {
        if (deathmatchTabButton != null)
        {
            TMP_Text dmLabel = deathmatchTabButton.GetComponentInChildren<TMP_Text>(true);
            if (dmLabel != null) dmLabel.text = "1V1";
        }
        if (tdmTabButton != null)
        {
            TMP_Text tdmLabel = tdmTabButton.GetComponentInChildren<TMP_Text>(true);
            if (tdmLabel != null) tdmLabel.text = "2V2";
        }
    }

    private void StopActiveFetch()
    {
        if (_fetchRoutine != null)
        {
            StopCoroutine(_fetchRoutine);
            _fetchRoutine = null;
        }
    }

    private void UpdateTabVisuals()
    {
        bool is1v1 = string.Equals(_currentMode, "1v1", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(_currentMode, "deathmatch", StringComparison.OrdinalIgnoreCase);
        if (deathmatchTabBg != null)
            deathmatchTabBg.color = is1v1 ? ColTabActive : ColTabInactive;
        if (tdmTabBg != null)
            tdmTabBg.color = is1v1 ? ColTabInactive : ColTabActive;
    }

    /// <summary>Coroutine gửi HTTP GET /api/game/leaderboard?queueType=...&amp;limit=20 (kèm Bearer JWT) và đổ dữ liệu lên bảng cuộn.</summary>
    private IEnumerator FetchLeaderboardRoutine(string mode)
    {
        ClearSpawnedRows();
        SetStatus("Loading...", true);
        if (refreshButton != null)
            refreshButton.interactable = false;

        string url = $"{BuildLeaderboardEndpoint()}?queueType={UnityWebRequest.EscapeURL(mode)}&limit=20";
        string jwt = AuthManager.Instance != null ? AuthManager.Instance.JwtToken : string.Empty;

        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            req.timeout = 10;
            if (!string.IsNullOrWhiteSpace(jwt))
                req.SetRequestHeader("Authorization", "Bearer " + jwt);

            yield return req.SendWebRequest();

            if (refreshButton != null)
                refreshButton.interactable = true;

            if (req.result != UnityWebRequest.Result.Success)
            {
                string detail = req.responseCode == 401
                    ? "Session expired. Please log in again."
                    : $"Failed to load leaderboard ({req.responseCode}): {req.error}";
                SetStatus(detail, true);
                _fetchRoutine = null;
                yield break;
            }

            string rawJson = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                SetStatus("No ranked matches recorded yet.", true);
                _fetchRoutine = null;
                yield break;
            }

            LeaderboardResponseDto data = null;
            try
            {
                data = JsonUtility.FromJson<LeaderboardResponseDto>(rawJson);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LeaderboardPanelController] JSON parse error: {ex.Message}");
            }

            if (data == null)
            {
                SetStatus("Invalid leaderboard response format.", true);
                _fetchRoutine = null;
                yield break;
            }

            if (seasonSubtitleText != null)
            {
                string sName = string.IsNullOrWhiteSpace(data.seasonName) ? "Season 1" : data.seasonName;
                string qLabel = string.Equals(mode, "2v2", StringComparison.OrdinalIgnoreCase)
                    ? "2V2 ĐẤU ĐỘI"
                    : (string.Equals(mode, "TDM", StringComparison.OrdinalIgnoreCase)
                        ? "TEAM DEATHMATCH"
                        : "1V1 ĐẤU ĐƠN");
                seasonSubtitleText.text = $"{sName.ToUpperInvariant()} • {qLabel} • TOP 20";
            }

            if (data.entries == null || data.entries.Length == 0)
            {
                SetStatus("No ranked matches recorded yet.", true);
                _fetchRoutine = null;
                yield break;
            }

            SetStatus(string.Empty, false);
            PopulateRows(data.entries);

            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1f;
        }

        _fetchRoutine = null;
    }

    private void PopulateRows(LeaderboardEntryDto[] entries)
    {
        if (rowsContainer == null || rowTemplate == null || entries == null)
            return;

        string localNakamaId = NakamaManager.Instance != null ? NakamaManager.Instance.LocalUserId : string.Empty;
        string localName = AuthManager.Instance != null ? AuthManager.Instance.PlayerDisplayName : string.Empty;

        int maxCount = Mathf.Min(20, entries.Length);
        for (int i = 0; i < maxCount; i++)
        {
            LeaderboardEntryDto entry = entries[i];
            if (entry == null) continue;

            GameObject rowGo = Instantiate(rowTemplate, rowsContainer);
            rowGo.name = $"LeaderboardRow_{i + 1}";
            rowGo.SetActive(true);

            bool isLocal =
                (!string.IsNullOrEmpty(localNakamaId) && !string.IsNullOrEmpty(entry.nakamaUserId) &&
                 string.Equals(entry.nakamaUserId, localNakamaId, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(localName) &&
                 string.Equals(entry.username, localName, StringComparison.OrdinalIgnoreCase));

            Image bg = rowGo.GetComponent<Image>();
            if (bg != null)
                bg.color = isLocal ? ColRowLocalBg : (i % 2 == 0 ? ColRowEvenBg : ColRowOddBg);

            Color textCol = isLocal ? ColCoralText : ColTextPrimary;
            SetChildTmp(rowGo.transform, "RankText", $"#{entry.rank}", textCol);
            SetChildTmp(rowGo.transform, "PlayerText", string.IsNullOrEmpty(entry.username) ? $"Player_{entry.userId}" : entry.username, textCol);
            SetChildTmp(rowGo.transform, "MmrText", entry.rating.ToString(), textCol);
            SetChildTmp(rowGo.transform, "RecordText", $"{entry.wins} / {entry.losses}", textCol);
        }
    }

    private static void SetChildTmp(Transform rowRoot, string childName, string value, Color color)
    {
        Transform child = rowRoot.Find(childName);
        if (child == null) return;
        TMP_Text tmp = child.GetComponent<TMP_Text>();
        if (tmp == null) return;
        tmp.text = value;
        tmp.color = color;
    }

    private void ClearSpawnedRows()
    {
        if (rowsContainer == null) return;

        for (int i = rowsContainer.childCount - 1; i >= 0; i--)
        {
            Transform child = rowsContainer.GetChild(i);
            if (child == null) continue;
            if (rowTemplate != null && child.gameObject == rowTemplate) continue;
            Destroy(child.gameObject);
        }
    }

    private void SetStatus(string msg, bool visible)
    {
        if (statusText == null) return;
        statusText.text = msg;
        statusText.gameObject.SetActive(visible);
    }

    /// <summary>Suy ra endpoint /api/game/leaderboard từ địa chỉ AuthManager.backendUrl (hoặc ServerConfigLoader) đang hoạt động.</summary>
    private static string BuildLeaderboardEndpoint()
    {
        string raw = AuthManager.Instance != null && !string.IsNullOrWhiteSpace(AuthManager.Instance.backendUrl)
            ? AuthManager.Instance.backendUrl.Trim()
            : ServerConfigLoader.ApplyToAuthUrl("http://localhost:5259/api/Auth");

        raw = raw.TrimEnd('/');
        int apiIdx = raw.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
        string hostBase = apiIdx >= 0 ? raw.Substring(0, apiIdx) : raw;
        return hostBase + "/api/game/leaderboard";
    }

    [Serializable]
    private sealed class LeaderboardEntryDto
    {
        public int rank;
        public string userId;
        public string username;
        public string nakamaUserId;
        public int rating;
        public int wins;
        public int losses;
        public int winStreak;
    }

    [Serializable]
    private sealed class LeaderboardResponseDto
    {
        public int seasonId;
        public string seasonName;
        public string queueType;
        public LeaderboardEntryDto[] entries;
    }
}

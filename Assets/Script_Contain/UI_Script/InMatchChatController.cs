using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using GameClient.Networking;
using Nakama;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// In-Match Realtime Chat (OP_CHAT = 8) in the Warm Sunset Glass style on Map1.
/// Anchored bottom-left above HealthPanel; auto-fades after 6s idle.
/// </summary>
public class InMatchChatController : MonoBehaviour
{
    public static bool IsChatOpen { get; private set; }
    public static bool WasClosedThisFrame => _lastClosedFrame == Time.frameCount;

    private static int _lastClosedFrame = -1;

    private const int MaxVisibleLines = 8;
    private const float AutoFadeDelaySeconds = 6f;
    private const float IdleCanvasAlpha = 0.35f;

    [Header("References")]
    [SerializeField] private NakamaMatchSync matchSync;
    [SerializeField] private CanvasGroup panelCanvasGroup;
    [SerializeField] private TMP_Text messagesText;
    [SerializeField] private TMP_Text hintText;
    [SerializeField] private GameObject inputBarRoot;
    [SerializeField] private TMP_InputField chatInputField;

    private readonly List<string> _lines = new List<string>(MaxVisibleLines);
    private readonly HashSet<string> _announcedJoinedUserIds = new HashSet<string>();
    private GameManager _gameManager;
    private MatchGameplayBridge _bridge;
    private CinemachineInputAxisController _inputAxisController;

    private bool _isSubscribed;
    private bool _teamChannelActive;
    private float _lastActivityUnscaledTime;
    private int _openedFrame = -1;

    private void Awake()
    {
        ResolveDependencies();
        IsChatOpen = false;
        _lastActivityUnscaledTime = Time.unscaledTime;

        if (inputBarRoot != null)
            inputBarRoot.SetActive(false);

        if (panelCanvasGroup != null)
        {
            panelCanvasGroup.alpha = 1f;
            panelCanvasGroup.interactable = false;
            panelCanvasGroup.blocksRaycasts = false;
        }

        if (chatInputField != null)
            chatInputField.characterLimit = 160;

        RefreshMessagesDisplay();
        RefreshHintText();
    }

    private void OnEnable()
    {
        ResolveDependencies();
        SubscribeEvents();
    }

    private void Start()
    {
        ResolveDependencies();
        SubscribeEvents();
        RefreshHintText();
    }

    private void OnDisable()
    {
        if (IsChatOpen)
            ForceCloseWithoutCursorLock();
        UnsubscribeEvents();
    }

    private void OnDestroy()
    {
        if (IsChatOpen)
            ForceCloseWithoutCursorLock();
        UnsubscribeEvents();
    }

    private void Update()
    {
        if (matchSync == null)
        {
            ResolveDependencies();
            SubscribeEvents();
        }

        if (!IsChatOpen)
        {
            if (!KeyBindManager.IsListeningForKey &&
                (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || KeyBindManager.GetKeyDown(GameAction.Chat)))
            {
                if (CanOpenChat())
                    OpenChat();
            }
        }
        else
        {
            if (Time.frameCount > _openedFrame)
            {
                if (Input.GetKeyDown(KeyCode.Tab) && _bridge != null && _bridge.IsTeamMode)
                {
                    _teamChannelActive = !_teamChannelActive;
                    RefreshHintText();
                }
                else if (Input.GetKeyDown(KeyCode.Escape))
                {
                    CloseChat(sendCurrentText: false);
                }
                else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    CloseChat(sendCurrentText: true);
                }
            }

            if (IsChatOpen && chatInputField != null && !chatInputField.isFocused)
            {
                chatInputField.Select();
                chatInputField.ActivateInputField();
            }
        }

        UpdateCanvasFade();
    }

    private void LateUpdate()
    {
        // Clear any character injected on the exact frame the 'T' key opened chat
        if (IsChatOpen && _openedFrame == Time.frameCount && chatInputField != null && !string.IsNullOrEmpty(chatInputField.text))
        {
            chatInputField.text = string.Empty;
            chatInputField.caretPosition = 0;
        }
    }

    private void ResolveDependencies()
    {
        if (matchSync == null)
            matchSync = FindFirstObjectByType<NakamaMatchSync>();
        if (_gameManager == null)
            _gameManager = FindFirstObjectByType<GameManager>();
        if (_bridge == null)
            _bridge = FindFirstObjectByType<MatchGameplayBridge>();
        if (_inputAxisController == null)
            _inputAxisController = FindFirstObjectByType<CinemachineInputAxisController>(FindObjectsInactive.Include);
    }

    private void SubscribeEvents()
    {
        if (_isSubscribed || matchSync == null)
            return;

        matchSync.OnChatReceived += HandleChatReceived;
        matchSync.OnOpponentJoined += HandleOpponentJoined;
        matchSync.OnOpponentLeft += HandleOpponentLeft;
        KeyBindManager.EnsureInstance().OnBindingsChanged += RefreshHintText;
        GameSettingsManager.EnsureInstance().OnSettingsChanged += RefreshHintText;
        _isSubscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (KeyBindManager.Instance != null)
            KeyBindManager.Instance.OnBindingsChanged -= RefreshHintText;
        if (GameSettingsManager.Instance != null)
            GameSettingsManager.Instance.OnSettingsChanged -= RefreshHintText;

        if (!_isSubscribed || matchSync == null)
        {
            _isSubscribed = false;
            return;
        }

        matchSync.OnChatReceived -= HandleChatReceived;
        matchSync.OnOpponentJoined -= HandleOpponentJoined;
        matchSync.OnOpponentLeft -= HandleOpponentLeft;
        _isSubscribed = false;
    }

    private bool CanOpenChat()
    {
        if (KeyBindManager.IsListeningForKey || KeyBindManager.WasCancelledThisFrame) return false;
        if (_gameManager != null && _gameManager.isMenuOpen) return false;
        if (BuyMenuController.IsBuyMenuOpen || BuyMenuController.WasClosedThisFrame) return false;
        if (_bridge != null && _bridge.MatchEnded) return false;

        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
        {
            var focusedInput = EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>();
            if (focusedInput != null && focusedInput != chatInputField && focusedInput.isFocused)
                return false;
        }

        return true;
    }

    /// <summary>Mở khung nhập chat trong trận, mở khóa con trỏ chuột và tạm tắt xoay camera.</summary>
    private void OpenChat()
    {
        IsChatOpen = true;
        _openedFrame = Time.frameCount;
        _lastActivityUnscaledTime = Time.unscaledTime;

        if (inputBarRoot != null)
            inputBarRoot.SetActive(true);

        if (panelCanvasGroup != null)
        {
            panelCanvasGroup.alpha = 1f;
            panelCanvasGroup.interactable = true;
            panelCanvasGroup.blocksRaycasts = true;
        }

        if (chatInputField != null)
        {
            chatInputField.text = string.Empty;
            chatInputField.Select();
            chatInputField.ActivateInputField();
        }

        if (_gameManager != null)
        {
            _gameManager.SetCursorState(true);
        }
        else
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            if (_inputAxisController != null)
                _inputAxisController.enabled = false;
        }

        RefreshHintText();
    }

    /// <summary>Đóng khung nhập chat; nếu nhấn Enter thì gửi tin nhắn qua NakamaMatchSync.SendChatAsync (kênh all hoặc team trong 2v2).</summary>
    private void CloseChat(bool sendCurrentText)
    {
        string pendingText = (sendCurrentText && chatInputField != null) ? chatInputField.text : string.Empty;

        IsChatOpen = false;
        _lastClosedFrame = Time.frameCount;
        _lastActivityUnscaledTime = Time.unscaledTime;

        if (chatInputField != null)
        {
            chatInputField.text = string.Empty;
            chatInputField.DeactivateInputField();
        }

        if (inputBarRoot != null)
            inputBarRoot.SetActive(false);

        if (panelCanvasGroup != null)
        {
            panelCanvasGroup.interactable = false;
            panelCanvasGroup.blocksRaycasts = false;
        }

        if (EventSystem.current != null && chatInputField != null &&
            EventSystem.current.currentSelectedGameObject == chatInputField.gameObject)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        if (sendCurrentText && !string.IsNullOrWhiteSpace(pendingText) && matchSync != null)
        {
            string channel = (_teamChannelActive && _bridge != null && _bridge.IsTeamMode) ? "team" : "all";
            _ = matchSync.SendChatAsync(pendingText, channel);
        }

        RestoreGameplayCursorIfAllowed();
        RefreshHintText();
    }

    private void ForceCloseWithoutCursorLock()
    {
        IsChatOpen = false;
        _lastClosedFrame = Time.frameCount;

        if (chatInputField != null)
            chatInputField.text = string.Empty;
        if (inputBarRoot != null)
            inputBarRoot.SetActive(false);
        if (panelCanvasGroup != null)
        {
            panelCanvasGroup.interactable = false;
            panelCanvasGroup.blocksRaycasts = false;
        }
    }

    private void RestoreGameplayCursorIfAllowed()
    {
        bool keepUnlocked =
            (_gameManager != null && _gameManager.isMenuOpen) ||
            BuyMenuController.IsBuyMenuOpen ||
            (_bridge != null && _bridge.MatchEnded);

        if (keepUnlocked)
            return;

        if (_gameManager != null)
        {
            _gameManager.SetCursorState(false);
        }
        else
        {
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
            if (_inputAxisController != null)
                _inputAxisController.enabled = true;
        }
    }

    /// <summary>Nhận gói OP_CHAT từ Server, bọc &lt;noparse&gt; chống tiêm rich-text tag và hiển thị kèm nhãn [TEAM] nếu là chat nội bộ đội.</summary>
    private void HandleChatReceived(NakamaMatchSync.ChatPayload payload)
    {
        if (payload == null || string.IsNullOrWhiteSpace(payload.text))
            return;

        string localUid = matchSync != null ? matchSync.LocalUserId : string.Empty;
        bool isLocal = !string.IsNullOrEmpty(localUid) &&
                       string.Equals(payload.userId, localUid, StringComparison.Ordinal);

        string rawName = !string.IsNullOrWhiteSpace(payload.username)
            ? payload.username
            : (!string.IsNullOrEmpty(payload.userId) && payload.userId.Length > 8 ? payload.userId.Substring(0, 8) : "Player");

        string nameColor = isLocal ? "#F69476" : "#FFE4D6";
        string safeName = WrapNoParse(rawName);
        string safeBody = WrapNoParse(payload.text.Replace('\r', ' ').Replace('\n', ' ').Trim());
        string channelPrefix = string.Equals(payload.channel, "team", StringComparison.OrdinalIgnoreCase)
            ? GameLocalization.T("<color=#61D2C6>[ĐỘI]</color> ", "<color=#61D2C6>[TEAM]</color> ")
            : string.Empty;

        AppendLine($"{channelPrefix}<color={nameColor}><b>{safeName}</b></color>: {safeBody}");
    }

    private void HandleOpponentJoined(IUserPresence presence)
    {
        if (presence == null) return;
        if (!string.IsNullOrEmpty(presence.UserId) && !_announcedJoinedUserIds.Add(presence.UserId))
            return;

        string display = ResolvePresenceName(presence);
        string sysTag = GameLocalization.T("[Hệ thống]", "[System]");
        string joinedVerb = GameLocalization.T("đã vào phòng", "joined");
        AppendLine($"<color=#FFE4D6>{sysTag}</color> {WrapNoParse(display)} {joinedVerb}");
    }

    private void HandleOpponentLeft(IUserPresence presence)
    {
        if (presence == null) return;
        if (!string.IsNullOrEmpty(presence.UserId))
            _announcedJoinedUserIds.Remove(presence.UserId);

        string display = ResolvePresenceName(presence);
        string sysTag = GameLocalization.T("[Hệ thống]", "[System]");
        string leftVerb = GameLocalization.T("đã rời phòng", "left");
        AppendLine($"<color=#FFE4D6>{sysTag}</color> {WrapNoParse(display)} {leftVerb}");
    }

    private static string ResolvePresenceName(IUserPresence presence)
    {
        if (!string.IsNullOrWhiteSpace(presence.Username))
            return presence.Username;
        if (!string.IsNullOrWhiteSpace(presence.UserId))
            return presence.UserId.Length > 8 ? presence.UserId.Substring(0, 8) : presence.UserId;
        return "Player";
    }

    private void AppendLine(string formattedLine)
    {
        _lines.Add(formattedLine);
        while (_lines.Count > MaxVisibleLines)
            _lines.RemoveAt(0);

        _lastActivityUnscaledTime = Time.unscaledTime;
        if (panelCanvasGroup != null)
            panelCanvasGroup.alpha = 1f;

        RefreshMessagesDisplay();
    }

    private void RefreshMessagesDisplay()
    {
        if (messagesText == null)
            return;

        messagesText.text = _lines.Count > 0 ? string.Join("\n", _lines) : string.Empty;
    }

    private void RefreshHintText()
    {
        if (hintText == null) return;
        string chatKey = KeyBindManager.GetKeyDisplayName(GameAction.Chat);
        bool teamMode = _bridge != null && _bridge.IsTeamMode;
        if (!teamMode) _teamChannelActive = false;

        if (IsChatOpen)
        {
            if (teamMode)
            {
                string chTag = _teamChannelActive
                    ? GameLocalization.T("[ĐỘI]", "[TEAM]")
                    : GameLocalization.T("[TẤT CẢ]", "[ALL]");
                hintText.text = GameLocalization.T(
                    $"{chTag} ENTER Gửi  ·  TAB Đổi kênh  ·  ESC Huỷ",
                    $"{chTag} ENTER Send  ·  TAB Switch Channel  ·  ESC Cancel");
            }
            else
            {
                hintText.text = GameLocalization.T("ENTER Gửi   ·   ESC Huỷ", "ENTER Send   ·   ESC Cancel");
            }
        }
        else
        {
            hintText.text = teamMode
                ? GameLocalization.T(
                    $"Nhấn [{chatKey}] hoặc ENTER để chat (TAB đổi Tất cả/Đội)",
                    $"Press [{chatKey}] or ENTER to chat (TAB All/Team)")
                : GameLocalization.T(
                    $"Nhấn [{chatKey}] hoặc ENTER để chat",
                    $"Press [{chatKey}] or ENTER to chat");
        }
    }

    private void UpdateCanvasFade()
    {
        if (panelCanvasGroup == null)
            return;

        // [UI/UX FIX] Chưa có tin nhắn nào thì ẩn hẳn khung chat (trước đây khung trống luôn chiếm góc màn hình)
        float idleAlpha = _lines.Count > 0 ? IdleCanvasAlpha : 0f;
        float targetAlpha = (IsChatOpen || (Time.unscaledTime - _lastActivityUnscaledTime) <= AutoFadeDelaySeconds)
            ? 1f
            : idleAlpha;

        panelCanvasGroup.alpha = Mathf.MoveTowards(panelCanvasGroup.alpha, targetAlpha, Time.unscaledDeltaTime * 2.5f);
    }

    private static string WrapNoParse(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        // Strip any "</noparse" or "<noparse" sequence case-insensitively so user input cannot break out of <noparse>
        string sanitized = Regex.Replace(raw, "</?noparse", string.Empty, RegexOptions.IgnoreCase);
        return $"<noparse>{sanitized}</noparse>";
    }
}

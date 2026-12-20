using UnityEngine;

/// <summary>
/// Bộ design token + tên hiển thị dùng chung cho UI (Harvest League).
/// Nguồn: _agents/gemini/T5_ui_from_story.md (Gemini dung hoà bảng màu của game và của
/// cốt truyện ChatGPT đề xuất trong _agents/chatgpt/T1_story_ideas.md). Claude chốt ở T6.
/// Đổi màu / tên ở đây thay vì viết cứng trong từng script.
/// </summary>
public static class UITheme
{
    // ---- Màu (design token) -------------------------------------------------
    public static readonly Color BgHudDark      = Hex(0x12, 0x0B, 0x07, 0.86f); // nền HUD, pill, banner
    public static readonly Color BgPanelYam     = Hex(0x38, 0x23, 0x39, 0.88f); // panel/thẻ shop, scoreboard, chat
    public static readonly Color TextPrimary    = Color.white;
    public static readonly Color TextCream      = Hex(0xFF, 0xF3, 0xDB, 1f);   // tiêu đề phụ, mô tả
    public static readonly Color AccentCoral    = Hex(0xF6, 0x94, 0x76, 1f);   // đang chọn, hành động chính
    public static readonly Color AccentHoney    = Hex(0xFF, 0xC8, 0x5A, 1f);   // tiền, match point
    public static readonly Color TeamRedSoil    = Hex(0xF2, 0x7A, 0x67, 1f);   // HTX Đất Đỏ, cảnh báo sát thương
    public static readonly Color TeamGreenCanal = Hex(0x61, 0xD2, 0xC6, 1f);   // HTX Kênh Xanh, giáp
    public static readonly Color SandMuted      = Hex(0xD5, 0xB8, 0x92, 1f);   // nhãn phụ
    public static readonly Color BgEliminated   = new Color(0.28f, 0.05f, 0.05f, 0.92f); // banner khi bị hạ

    private static Color Hex(int r, int g, int b, float a) => new Color(r / 255f, g / 255f, b / 255f, a);

    // ---- Tên hiển thị (Harvest League) -------------------------------------
    public static string MapDisplayName(string sceneOrMap)
    {
        if (string.IsNullOrWhiteSpace(sceneOrMap)) return "Bến Kho Lạnh";
        switch (sceneOrMap.Trim())
        {
            case "Map1": return "Bến Kho Lạnh";
            case "Map_DesertArena": return "Trạm Cát Khô";
            case "Random": return "Ngẫu nhiên";
            default: return sceneOrMap;
        }
    }

    public static string ModeDisplayName(string gameMode)
    {
        if (string.IsNullOrWhiteSpace(gameMode)) return "Đấu Đơn 1v1";
        string m = gameMode.Trim().ToUpperInvariant();
        if (m == "1V1") return "Đấu Đơn 1v1";
        if (m == "2V2") return "Đấu Đội 2v2";
        if (m == "TDM" || m == "TEAMDEATHMATCH") return "Trận Liên Đội";
        if (m == "PVE" || m == "TRAINING") return "Phòng Tập PvE";
        return "Vòng Tuyển Cá Nhân";
    }

    public static string TeamDisplayName(string team)
    {
        if (string.Equals(team, "Red", System.StringComparison.OrdinalIgnoreCase)) return "Đất Đỏ";
        if (string.Equals(team, "Blue", System.StringComparison.OrdinalIgnoreCase)) return "Kênh Xanh";
        return string.Empty;
    }

    /// <summary>Server gửi loại súng (rifle, smg...) trong OP_DAMAGE -> nhãn ngắn cho kill feed.</summary>
    public static string WeaponClassLabel(string weaponClassOrId)
    {
        if (string.IsNullOrWhiteSpace(weaponClassOrId)) return "súng";
        switch (weaponClassOrId.Trim().ToLowerInvariant())
        {
            case "rifle": case "ak47": case "m16a1": return "Súng trường";
            case "smg": case "hk_mp5": return "Tiểu liên";
            case "pistol": case "fn_five_seven": return "Súng lục";
            case "shotgun": return "Shotgun";
            case "sniper": case "barrett_m82a1": return "Bắn tỉa";
            default: return weaponClassOrId;
        }
    }

    /// <summary>Lý do thưởng tiền (server gửi tiếng Anh) -> tiếng Việt, giữ nguyên nếu không biết.</summary>
    public static string RewardReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return string.Empty;
        string r = reason.Trim().ToLowerInvariant();
        if (r.Contains("loss")) return "hỗ trợ tái trang bị";
        if (r.Contains("win")) return "thưởng thắng round";
        if (r.Contains("kill")) return "thưởng hạ gục";
        return reason;
    }

    // ===== [Vòng 4 — T12] Nội dung Harvest League (ChatGPT T8: _agents/chatgpt/T8_onboarding_copy.md) =====
    public const string LeagueName = "HARVEST LEAGUE";
    public const string Tagline = "Khoai lang vào giải, thắng năm round để giữ mùa vụ.";
    public const string IntroLogin = "Harvest League là giải đấu mô phỏng của các hợp tác xã khoai lang.";
    public const string IntroMenuTeams = "Đất Đỏ và Kênh Xanh tranh quyền ưu tiên dùng kho lạnh trước đợt nắng nóng.";
    public const string IntroMenuGear = "Súng lơ lửng nhờ ngàm từ tính.";

    /// <summary>Mô tả ngắn của map cho thẻ chờ/tải map.</summary>
    public static string MapDescription(string sceneName)
    {
        switch (sceneName)
        {
            case "Map1": return "Những container từng chở khoai đi phân phối nay dựng thành sân thi đấu.";
            case "Map_DesertArena": return "Sân thi đấu nằm cạnh một trạm tưới bỏ hoang giữa vùng cát khô.";
            default: return string.Empty;
        }
    }

    /// <summary>Mẹo chơi theo map.</summary>
    public static string MapTip(string sceneName)
    {
        switch (sceneName)
        {
            case "Map1": return "Nấp sau container và kiểm tra góc khuất trước khi băng qua lối trống.";
            case "Map_DesertArena": return "Chọn chỗ nấp tiếp theo trước khi băng qua khoảng trống.";
            default: return string.Empty;
        }
    }

    /// <summary>Tạo một dòng chữ TMP gắn vào canvas lúc chạy (dùng cho khối thương hiệu ở login/menu).</summary>
    public static TMPro.TextMeshProUGUI CreateRuntimeLabel(Transform parent, string name, Vector2 anchor, Vector2 pos,
        Vector2 size, float fontSize, Color color, TMPro.TMP_FontAsset font, TMPro.FontStyles style = TMPro.FontStyles.Normal)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TMPro.TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = go.GetComponent<TMPro.TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        tmp.fontSize = fontSize;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMax = fontSize;
        tmp.fontSizeMin = Mathf.Max(10f, fontSize * 0.6f);
        tmp.fontStyle = style;
        tmp.alignment = TMPro.TextAlignmentOptions.Center;
        tmp.textWrappingMode = TMPro.TextWrappingModes.Normal;
        tmp.color = color;
        tmp.raycastTarget = false;
        return tmp;
    }
}

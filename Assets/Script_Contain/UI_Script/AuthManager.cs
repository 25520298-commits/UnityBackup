using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
using System.Text;
using PlayFab;

/// <summary>
/// Singleton quản lý phiên xác thực phía Unity Client: gọi REST API tới GameBackend (/api/Auth/*),
/// lưu trữ JWT, RefreshToken, NakamaToken, PlayFabId xuyên suốt các Scene bằng DontDestroyOnLoad.
/// </summary>
public class AuthManager : MonoBehaviour
{
    public static AuthManager Instance { get; private set; }

    public bool IsLoggedIn { get; private set; } = false;
    public string JwtToken { get; private set; }
    public string RefreshToken { get; private set; }
    public string UserId { get; private set; }
    public string NakamaUserId { get; private set; }
    public string NakamaToken { get; private set; }
    public string NakamaRefreshToken { get; private set; }
    public string PlayFabId { get; private set; }
    public string PlayerDisplayName { get; private set; }

    [Header("Backend Settings")]
    [Tooltip("Backend IP/URL (e.g., http://localhost:5259/api/Auth or https://fpsgamebackend.duckdns.org/api/Auth)")]
    public string backendUrl = "http://localhost:5259/api/Auth";
    private const int RequestTimeoutSeconds = 10;

    /// <summary>Khởi tạo Singleton AuthManager, giữ tồn tại qua các Scene và tự nạp backendUrl từ server_config.json.</summary>
    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        backendUrl = ServerConfigLoader.ApplyToAuthUrl(backendUrl);
    }

    // ==================== 1. ĐĂNG NHẬP ====================
    /// <summary>Gửi yêu cầu đăng nhập (POST /api/Auth/login) tới GameBackend và trả kết quả về callback onSuccess/onError.</summary>
    public void Login(string email, string password, System.Action<string> onError, System.Action onSuccess)
    {
        StartCoroutine(LoginRoutine(email, password, onError, onSuccess));
    }

    /// <summary>Coroutine gọi POST /api/Auth/login, phân tích JWT + NakamaToken + PlayFabId và lưu trạng thái đăng nhập.</summary>
    IEnumerator LoginRoutine(string email, string password, System.Action<string> onError, System.Action onSuccess)
    {
        var loginData = new LoginRequestDTO { Email = email, Password = password };
        string json = JsonUtility.ToJson(loginData);

        using (UnityWebRequest req = new UnityWebRequest($"{backendUrl}/login", "POST"))
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = RequestTimeoutSeconds;

            yield return req.SendWebRequest();

            string responseText = req.downloadHandler.text;

            if (req.result != UnityWebRequest.Result.Success)
            {
                if (req.result == UnityWebRequest.Result.ConnectionError)
                {
                    onError?.Invoke("Cannot connect to server. Please check backend service!");
                    yield break;
                }

                if (req.responseCode == 429)
                {
                    onError?.Invoke("Too many requests. Please try again in 1 minute!");
                    yield break;
                }

                var errObj = TryParseServerMessage(responseText);
                onError?.Invoke(!string.IsNullOrEmpty(errObj?.message) ? errObj.message : "Invalid email or password!");
                yield break;
            }

            var response = JsonUtility.FromJson<LoginResponseDTO>(responseText);
            if (response == null || string.IsNullOrEmpty(response.token))
            {
                onError?.Invoke("Invalid login response from the server!");
                yield break;
            }

            JwtToken = response.token;
            RefreshToken = response.refreshToken;
            UserId = response.userId;
            PlayerDisplayName = response.username;
            NakamaUserId = response.nakamaUserId;
            NakamaToken = response.nakamaToken;
            NakamaRefreshToken = response.nakamaRefreshToken;
            PlayFabId = response.playFabId;

            if (!string.IsNullOrEmpty(response.sessionTicket))
                PlayFabSettings.staticPlayer.ClientSessionTicket = response.sessionTicket;
            if (!string.IsNullOrEmpty(response.playFabId))
                PlayFabSettings.staticPlayer.PlayFabId = response.playFabId;
            if (!string.IsNullOrEmpty(response.entityToken))
                PlayFabSettings.staticPlayer.EntityToken = response.entityToken;

            IsLoggedIn = true;
            onSuccess?.Invoke();
        }
    }

    // ==================== 2. ĐĂNG KÝ ====================
    /// <summary>Gửi yêu cầu đăng ký tài khoản mới (POST /api/Auth/register) với email, mật khẩu và tên hiển thị.</summary>
    public void Register(string email, string password, string username, System.Action<string> onSuccess, System.Action<string> onError)
    {
        StartCoroutine(RegisterRoutine(email, password, username, onSuccess, onError));
    }

    /// <summary>Coroutine gọi POST /api/Auth/register và xử lý mã phản hồi (bao gồm 429 Rate Limit).</summary>
    IEnumerator RegisterRoutine(string email, string password, string username, System.Action<string> onSuccess, System.Action<string> onError)
    {
        var registerData = new RegisterRequestDTO { Email = email, Password = password, Username = username };
        string json = JsonUtility.ToJson(registerData);

        using (UnityWebRequest req = new UnityWebRequest($"{backendUrl}/register", "POST"))
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = RequestTimeoutSeconds;

            yield return req.SendWebRequest();

            string responseText = req.downloadHandler.text;
            var parsed = TryParseServerMessage(responseText);

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(parsed?.message ?? "Account created successfully!");
            }
            else
            {
                if (req.responseCode == 429)
                {
                    onError?.Invoke("Too many requests. Please try again in 1 minute!");
                    yield break;
                }

                string serverMsg = !string.IsNullOrEmpty(parsed?.message) ? parsed.message : req.error;
                onError?.Invoke("Error: " + serverMsg);
            }
        }
    }

    // ==================== 3. QUÊN MẬT KHẨU (BƯỚC 1: GỬI MÃ VỀ EMAIL) ====================
    /// <summary>Bước 1 khôi phục mật khẩu: gửi yêu cầu POST /api/Auth/forgot-password để server gửi mã OTP 6 số về email.</summary>
    public void ForgotPassword(string email, System.Action<string> onSuccess, System.Action<string> onError)
    {
        StartCoroutine(ForgotRoutine(email, onSuccess, onError));
    }

    /// <summary>Coroutine gửi email khôi phục mật khẩu tới GameBackend (tự in devToken ở Console nếu server chạy chế độ Dev).</summary>
    IEnumerator ForgotRoutine(string email, System.Action<string> onSuccess, System.Action<string> onError)
    {
        var forgotData = new ForgotPasswordRequestDTO { Email = email };
        string json = JsonUtility.ToJson(forgotData);

        using (UnityWebRequest req = new UnityWebRequest($"{backendUrl}/forgot-password", "POST"))
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = RequestTimeoutSeconds;

            yield return req.SendWebRequest();

            string responseText = req.downloadHandler.text;
            var parsed = TryParseServerMessage(responseText);

            if (req.result == UnityWebRequest.Result.Success)
            {
                if (!string.IsNullOrEmpty(parsed?.devToken))
                    Debug.Log($"<color=yellow>[DEV] Your recovery code is: {parsed.devToken}</color>");

                onSuccess?.Invoke(parsed?.message ?? "Recovery code has been sent to your email!");
            }
            else
            {
                if (req.responseCode == 429)
                {
                    onError?.Invoke("You are sending requests too quickly. Please wait 1 minute!");
                    yield break;
                }

                string serverMsg = !string.IsNullOrEmpty(parsed?.message) ? parsed.message : req.error;
                onError?.Invoke("Error: " + serverMsg);
            }
        }
    }

    // ==================== 4. ĐẶT LẠI MẬT KHẨU (BƯỚC 2: KIỂM TRA MÃ & ĐỔI MẬT KHẨU) ====================
    /// <summary>Bước 2 khôi phục mật khẩu: gửi email + mã OTP + mật khẩu mới tới POST /api/Auth/reset-password.</summary>
    public void ResetPassword(string email, string token, string newPassword, System.Action<string> onSuccess, System.Action<string> onError)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            onError?.Invoke("Verification code cannot be empty!");
            return;
        }
        StartCoroutine(ResetPasswordRoutine(email, token, newPassword, onSuccess, onError));
    }

    /// <summary>Coroutine gọi POST /api/Auth/reset-password để xác thực mã OTP và cập nhật mật khẩu mới trên PostgreSQL.</summary>
    IEnumerator ResetPasswordRoutine(string email, string token, string newPassword, System.Action<string> onSuccess, System.Action<string> onError)
    {
        var resetData = new ResetPasswordRequestDTO
        {
            Email = email.Trim(),
            Token = token.Trim(),
            NewPassword = newPassword
        };
        string json = JsonUtility.ToJson(resetData);

        using (UnityWebRequest req = new UnityWebRequest($"{backendUrl}/reset-password", "POST"))
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = RequestTimeoutSeconds;

            yield return req.SendWebRequest();

            string responseText = req.downloadHandler.text;
            var parsed = TryParseServerMessage(responseText);

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(parsed?.message ?? "Password reset successfully!");
            }
            else
            {
                if (req.responseCode == 429)
                {
                    onError?.Invoke("Too many requests. Please try again in 1 minute!");
                    yield break;
                }

                string serverMsg = !string.IsNullOrEmpty(parsed?.message) ? parsed.message : req.error;
                onError?.Invoke("Error: " + serverMsg);
            }
        }
    }

    // ==================== 5. ĐỔI MẬT KHẨU KHI ĐÃ ĐĂNG NHẬP (YÊU CẦU JWT) ====================
    /// <summary>Đổi mật khẩu cho tài khoản đang đăng nhập bằng Bearer JWT (POST /api/Auth/change-password).</summary>
    public void ChangePassword(string oldPassword, string newPassword, System.Action<string> onSuccess, System.Action<string> onError)
    {
        if (string.IsNullOrEmpty(JwtToken))
        {
            onError?.Invoke("You are not logged in!");
            return;
        }
        StartCoroutine(ChangePasswordRoutine(oldPassword, newPassword, onSuccess, onError));
    }

    /// <summary>Coroutine đính kèm header Authorization: Bearer &lt;JwtToken&gt; gửi yêu cầu đổi mật khẩu sang GameBackend.</summary>
    IEnumerator ChangePasswordRoutine(string oldPassword, string newPassword, System.Action<string> onSuccess, System.Action<string> onError)
    {
        var changeData = new ChangePasswordRequestDTO { OldPassword = oldPassword, NewPassword = newPassword };
        string json = JsonUtility.ToJson(changeData);

        using (UnityWebRequest req = new UnityWebRequest($"{backendUrl}/change-password", "POST"))
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", $"Bearer {JwtToken}");
            req.timeout = RequestTimeoutSeconds;

            yield return req.SendWebRequest();

            string responseText = req.downloadHandler.text;
            var parsed = TryParseServerMessage(responseText);

            if (req.result == UnityWebRequest.Result.Success)
            {
                onSuccess?.Invoke(parsed?.message ?? "Password changed successfully!");
            }
            else
            {
                string serverMsg = !string.IsNullOrEmpty(parsed?.message) ? parsed.message : req.error;
                onError?.Invoke("Error: " + serverMsg);
            }
        }
    }

    // ==================== 6. ĐĂNG XUẤT ====================
    /// <summary>Đăng xuất toàn bộ phiên phía Client: xóa JWT/NakamaToken/PlayFab credentials và ngắt WebSocket Nakama.</summary>
    public void Logout()
    {
        IsLoggedIn = false;
        JwtToken = null;
        RefreshToken = null;
        UserId = null;
        NakamaUserId = null;
        NakamaToken = null;
        NakamaRefreshToken = null;
        PlayFabId = null;
        PlayerDisplayName = null;

        if (NakamaManager.Instance != null)
        {
            _ = NakamaManager.Instance.DisconnectAsync();
        }

        PlayFabSettings.staticPlayer.ClientSessionTicket = null;
        PlayFabSettings.staticPlayer.EntityToken = null;
        PlayFabSettings.staticPlayer.PlayFabId = null;
        PlayFabClientAPI.ForgetAllCredentials();

        PlayerPrefs.DeleteKey("PlayFabSessionTicket");
        PlayerPrefs.DeleteKey("PlayFabId");
        PlayerPrefs.Save();

        Debug.Log("<color=green>Logged out!</color>");
    }

    // ==================== HÀM PHỤ TRỢ PARSE JSON AN TOÀN ====================
    /// <summary>Parse chuỗi JSON phản hồi lỗi/thành công từ GameBackend một cách an toàn, không ném ngoại lệ nếu JSON lỗi.</summary>
    private ServerMessageDTO TryParseServerMessage(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonUtility.FromJson<ServerMessageDTO>(json);
        }
        catch
        {
            return null;
        }
    }

    // ==================== CÁC LỚP DTO ====================
    [System.Serializable] private class LoginRequestDTO { public string Email; public string Password; }
    [System.Serializable]
    private class LoginResponseDTO
    {
        public string token;
        public string refreshToken;
        public string userId;
        public string username;
        public string nakamaUserId;
        public string nakamaToken;
        public string nakamaRefreshToken;
        public string playFabId;
        public string sessionTicket;
        public string entityToken;
    }
    [System.Serializable] private class RegisterRequestDTO { public string Email; public string Password; public string Username; }
    [System.Serializable] private class ForgotPasswordRequestDTO { public string Email; }
    [System.Serializable] private class ResetPasswordRequestDTO { public string Email; public string Token; public string NewPassword; }
    [System.Serializable] private class ChangePasswordRequestDTO { public string OldPassword; public string NewPassword; }
    [System.Serializable] private class ServerMessageDTO { public string message; public string devToken; }
}
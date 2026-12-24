namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Classifies XIVLauncher's authentication error text after Enhancer has already
/// submitted an OTP. UI Automation can expose the error and OTP timing guidance
/// as separate text elements, so classification must consider the whole dialog.
/// </summary>
public static class OtpAuthenticationRejectionDetector
{
    public static bool IsRetryableOAuthRejection(IReadOnlyList<string> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        var normalized = segments
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .Select(segment => segment.Trim().ToLowerInvariant())
            .ToArray();

        if (normalized.Length == 0)
            return false;

        foreach (var segment in normalized)
        {
            var mentionsOtp =
                segment.Contains("otp", StringComparison.Ordinal) ||
                segment.Contains("one-time password", StringComparison.Ordinal) ||
                segment.Contains("one time password", StringComparison.Ordinal) ||
                segment.Contains("authenticator code", StringComparison.Ordinal) ||
                segment.Contains("verification code", StringComparison.Ordinal) ||
                segment.Contains("ワンタイムパスワード", StringComparison.Ordinal) ||
                segment.Contains("認証コード", StringComparison.Ordinal) ||
                segment.Contains("一次性密碼", StringComparison.Ordinal) ||
                segment.Contains("一次性密码", StringComparison.Ordinal) ||
                segment.Contains("驗證碼", StringComparison.Ordinal) ||
                segment.Contains("验证码", StringComparison.Ordinal) ||
                segment.Contains("動態密碼", StringComparison.Ordinal) ||
                segment.Contains("动态密码", StringComparison.Ordinal);

            var indicatesRejection =
                segment.Contains("invalid", StringComparison.Ordinal) ||
                segment.Contains("incorrect", StringComparison.Ordinal) ||
                segment.Contains("wrong", StringComparison.Ordinal) ||
                segment.Contains("not valid", StringComparison.Ordinal) ||
                segment.Contains("does not match", StringComparison.Ordinal) ||
                segment.Contains("already used", StringComparison.Ordinal) ||
                segment.Contains("already been used", StringComparison.Ordinal) ||
                segment.Contains("expired", StringComparison.Ordinal) ||
                segment.Contains("不正確", StringComparison.Ordinal) ||
                segment.Contains("不正确", StringComparison.Ordinal) ||
                segment.Contains("錯誤", StringComparison.Ordinal) ||
                segment.Contains("错误", StringComparison.Ordinal) ||
                segment.Contains("無效", StringComparison.Ordinal) ||
                segment.Contains("无效", StringComparison.Ordinal) ||
                segment.Contains("已使用", StringComparison.Ordinal) ||
                segment.Contains("過期", StringComparison.Ordinal) ||
                segment.Contains("过期", StringComparison.Ordinal) ||
                segment.Contains("間違", StringComparison.Ordinal) ||
                segment.Contains("誤り", StringComparison.Ordinal);

            if (mentionsOtp && indicatesRejection)
                return true;
        }

        // XIVLauncher appends the OTP clock / 30-second guidance to every
        // OauthLoginException whenever an OTP value was submitted. Therefore this
        // dialog proves that the sign-in was rejected after OTP submission, but it
        // cannot distinguish a stale OTP from an incorrect saved password. Keep
        // this retryable only when both the invalid-credentials text and the
        // separate OTP-specific timing guidance are present.
        var dialogText = string.Join(" ", normalized);
        var hasOtpAndTimeReference =
            (dialogText.Contains("otp", StringComparison.Ordinal) &&
             (dialogText.Contains("time", StringComparison.Ordinal) ||
              dialogText.Contains("clock", StringComparison.Ordinal) ||
              dialogText.Contains("時間", StringComparison.Ordinal) ||
              dialogText.Contains("時鐘", StringComparison.Ordinal) ||
              dialogText.Contains("设备", StringComparison.Ordinal) ||
              dialogText.Contains("設備", StringComparison.Ordinal))) ||
            (dialogText.Contains("authenticator", StringComparison.Ordinal) &&
             (dialogText.Contains("time", StringComparison.Ordinal) ||
              dialogText.Contains("clock", StringComparison.Ordinal) ||
              dialogText.Contains("時間", StringComparison.Ordinal) ||
              dialogText.Contains("時鐘", StringComparison.Ordinal)));

        var hasWaitGuidance =
            dialogText.Contains("30 seconds", StringComparison.Ordinal) ||
            dialogText.Contains("30 second", StringComparison.Ordinal) ||
            dialogText.Contains("30 秒", StringComparison.Ordinal) ||
            dialogText.Contains("30秒", StringComparison.Ordinal) ||
            dialogText.Contains("等待", StringComparison.Ordinal) ||
            dialogText.Contains("wait", StringComparison.Ordinal);

        var hasOtpTimingGuidance = hasOtpAndTimeReference && hasWaitGuidance;

        var indicatesInvalidPassword =
            dialogText.Contains("password entered is invalid", StringComparison.Ordinal) ||
            dialogText.Contains("invalid password", StringComparison.Ordinal) ||
            dialogText.Contains("password is invalid", StringComparison.Ordinal) ||
            dialogText.Contains("密碼不正確", StringComparison.Ordinal) ||
            dialogText.Contains("密碼錯誤", StringComparison.Ordinal);

        return hasOtpTimingGuidance && indicatesInvalidPassword;
    }
}

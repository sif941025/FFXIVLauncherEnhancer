using FFXIVLauncherEnhancer.Services;

public static class OtpAuthenticationRejectionDetectorTests
{
    public static int Run()
    {
        var failures = 0;
        var cases = new (string Name, string[] Segments, bool Expected)[]
        {
            ("OTP and rejection in the same segment are detected",
                ["The OTP verification code is invalid."], true),
            ("screenshot-style split OAuth credential error and Traditional Chinese OTP timing advice are detected",
                [
                    "The password entered is invalid. Please enter a valid password.",
                    "請仔細檢查您的 OTP 設備的時間是否正確。如果您最近正在登入，請等待 30 秒後再次登入。"
                ], true),
            ("split OAuth credential error and English OTP timing advice are detected",
                [
                    "The password entered is invalid.",
                    "Please check that your OTP device time is correct. If you recently logged in, wait 30 seconds and try again."
                ], true),
            ("generic wait message without OTP timing guidance is not classified as an OTP rejection",
                [
                    "The password entered is invalid.",
                    "If you recently logged in, wait 30 seconds and try again."
                ], false),
            ("OTP clock advice without an authentication rejection is not classified as a rejection",
                ["Please check that your OTP device time is correct."], false),
            ("unrelated invalid password message is not classified as an OTP rejection",
                ["The password entered is invalid. Please enter a valid password."], false)
        };

        foreach (var test in cases)
        {
            var actual = OtpAuthenticationRejectionDetector.IsRetryableOAuthRejection(test.Segments);
            var passed = actual == test.Expected;
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {test.Name} (expected={test.Expected}, actual={actual})");
            if (!passed)
                failures++;
        }

        Console.WriteLine($"{cases.Length - failures}/{cases.Length} OTP authentication rejection detector tests passed.");
        return failures;
    }
}

namespace ChatRoom.Api.Services;

public static class EmailTemplates
{
    public static (string Subject, string HtmlBody, string TextBody) VerificationCode(string code, string frontendBaseUrl)
    {
        var subject = "Your ChatRoom verification code";
        var htmlBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; line-height: 1.6; color: #333; }}
        .container {{ max-width: 600px; margin: 0 auto; padding: 20px; }}
        .code {{ background: #f5f5f5; border: 1px solid #ddd; border-radius: 4px; padding: 16px; text-align: center; font-size: 24px; letter-spacing: 4px; font-weight: bold; color: #2563eb; }}
        .footer {{ margin-top: 24px; font-size: 12px; color: #666; }}
    </style>
</head>
<body>
    <div class=""container"">
        <h2>Verify your email address</h2>
        <p>Welcome to ChatRoom! Use the following code to verify your email address:</p>
        <div class=""code"">{code}</div>
        <p>This code expires in 15 minutes and can only be used once.</p>
        <p>If you didn't create a ChatRoom account, you can safely ignore this email.</p>
        <div class=""footer"">
            <p>ChatRoom Team</p>
        </div>
    </div>
</body>
</html>";
        var textBody = $@"Verify your email address

Welcome to ChatRoom! Use the following code to verify your email address:

{code}

This code expires in 15 minutes and can only be used once.

If you didn't create a ChatRoom account, you can safely ignore this email.

ChatRoom Team";

        return (subject, htmlBody, textBody);
    }

    public static (string Subject, string HtmlBody, string TextBody) PasswordReset(string resetLink, string frontendBaseUrl)
    {
        var subject = "Reset your ChatRoom password";
        var htmlBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; line-height: 1.6; color: #333; }}
        .container {{ max-width: 600px; margin: 0 auto; padding: 20px; }}
        .button {{ display: inline-block; background: #2563eb; color: white; padding: 12px 24px; border-radius: 4px; text-decoration: none; font-weight: bold; }}
        .footer {{ margin-top: 24px; font-size: 12px; color: #666; }}
    </style>
</head>
<body>
    <div class=""container"">
        <h2>Reset your password</h2>
        <p>You requested a password reset for your ChatRoom account. Click the button below to set a new password:</p>
        <p style=""text-align: center; margin: 24px 0;"">
            <a href=""{resetLink}"" class=""button"">Reset Password</a>
        </p>
        <p>Or copy this link into your browser:</p>
        <p style=""word-break: break-all; color: #2563eb;"">{resetLink}</p>
        <p>This link expires in 30 minutes and can only be used once.</p>
        <p>If you didn't request a password reset, you can safely ignore this email.</p>
        <div class=""footer"">
            <p>ChatRoom Team</p>
        </div>
    </div>
</body>
</html>";
        var textBody = $@"Reset your password

You requested a password reset for your ChatRoom account. Click the link below to set a new password:

{resetLink}

This link expires in 30 minutes and can only be used once.

If you didn't request a password reset, you can safely ignore this email.

ChatRoom Team";

        return (subject, htmlBody, textBody);
    }

    public static (string Subject, string HtmlBody, string TextBody) PasswordChanged(string frontendBaseUrl)
    {
        var subject = "Your ChatRoom password has been changed";
        var htmlBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; line-height: 1.6; color: #333; }}
        .container {{ max-width: 600px; margin: 0 auto; padding: 20px; }}
        .footer {{ margin-top: 24px; font-size: 12px; color: #666; }}
    </style>
</head>
<body>
    <div class=""container"">
        <h2>Password changed</h2>
        <p>Your ChatRoom password has been successfully changed.</p>
        <p>If you didn't make this change, please contact support immediately.</p>
        <div class=""footer"">
            <p>ChatRoom Team</p>
        </div>
    </div>
</body>
</html>";
        var textBody = $@"Password changed

Your ChatRoom password has been successfully changed.

If you didn't make this change, please contact support immediately.

ChatRoom Team";

        return (subject, htmlBody, textBody);
    }
}
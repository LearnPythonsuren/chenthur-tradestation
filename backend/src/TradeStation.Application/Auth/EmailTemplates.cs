using System.Net;
using TradeStation.Application.Abstractions;

namespace TradeStation.Application.Auth;

internal static class EmailTemplates
{
    private const string Product = "Chenthur TradeStation";

    public static EmailMessage VerifyEmail(string to, string name, string link, int hours) => Build(
        to,
        $"Verify your {Product} e-mail address",
        $"Hello {name},\n\nConfirm your e-mail address to finish setting up your account:\n{link}\n\nThis link expires in {hours} hours. If you did not create an account, ignore this message.",
        link,
        "Verify e-mail");

    public static EmailMessage AlreadyRegistered(string to, string loginLink, string resetLink) => Build(
        to,
        $"{Product}: sign-up attempt with your e-mail",
        $"Someone tried to create a {Product} account with this e-mail address, which already has an account.\n\nIf it was you, sign in here: {loginLink}\nForgot your password? Reset it here: {resetLink}\n\nIf it was not you, you can ignore this message.",
        loginLink,
        "Sign in");

    public static EmailMessage PasswordReset(string to, string name, string link, int minutes) => Build(
        to,
        $"Reset your {Product} password",
        $"Hello {name},\n\nUse this link to choose a new password:\n{link}\n\nThe link expires in {minutes} minutes and can be used once. If you did not ask for this, ignore this message; your password has not changed.",
        link,
        "Reset password");

    public static EmailMessage PasswordChanged(string to, string name) => Build(
        to,
        $"Your {Product} password was changed",
        $"Hello {name},\n\nYour password was just changed and all other sessions were signed out. If this was not you, reset your password immediately and contact support.",
        null,
        null);

    public static EmailMessage NewDeviceSignIn(string to, string name, string device, DateTimeOffset at) => Build(
        to,
        $"New sign-in to your {Product} account",
        $"Hello {name},\n\nYour account was signed in from a new device ({device}) at {at:yyyy-MM-dd HH:mm} UTC. If this was not you, change your password and revoke the session under Settings > Security.",
        null,
        null);

    private static EmailMessage Build(string to, string subject, string text, string? link, string? linkLabel)
    {
        var htmlBody = string.Join(
            string.Empty,
            text.Split("\n\n").Select(p => $"<p>{WebUtility.HtmlEncode(p).Replace("\n", "<br>", StringComparison.Ordinal)}</p>"));
        if (link is not null && linkLabel is not null)
        {
            htmlBody += $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">{WebUtility.HtmlEncode(linkLabel)}</a></p>";
        }

        return new EmailMessage(to, subject, text, $"<!doctype html><html><body style=\"font-family:sans-serif\">{htmlBody}</body></html>");
    }
}

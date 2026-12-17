using System;
using System.Configuration;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using System.Web;

namespace WebAPI.Helpers
{
    /// <summary>
    /// Sends the app's emails. SMTP credentials come from Secrets.config (appSettings), never from code.
    /// Mail.Mode = "smtp" (default) sends through Gmail; "file" writes the message to App_Data/outbox instead
    /// (local development and tests: nothing leaves the machine).
    /// </summary>
    public static class EmailSender
    {
        public static string Mode { get { return (ConfigurationManager.AppSettings["Mail.Mode"] ?? "smtp").Trim().ToLowerInvariant(); } }

        public static void SendConfirmationCode(string toEmail, int code)
        {
            Send(toEmail, "קוד האימות שלך ל-Fantasy League צ'כונה",
                EmailTemplates.Layout("אימות כתובת מייל",
                    "ברוכים הבאים! הזינו את הקוד הבא באפליקציה כדי להשלים את ההרשמה:",
                    EmailTemplates.Code(code.ToString()),
                    "הקוד תקף לבקשה האחרונה בלבד. אם לא ביקשתם להירשם, אפשר להתעלם מהמייל."),
                "אימות כתובת מייל\r\n\r\nקוד האימות שלך: " + code + "\r\n\r\nאם לא ביקשת להירשם, התעלם מהמייל.");
        }

        public static void SendNewPassword(string toEmail, string password)
        {
            Send(toEmail, "הסיסמה החדשה שלך ל-Fantasy League צ'כונה",
                EmailTemplates.Layout("סיסמה חדשה",
                    "ביקשתם לאפס את הסיסמה. זו הסיסמה הזמנית החדשה שלכם:",
                    EmailTemplates.Code(password),
                    "היכנסו עם הסיסמה הזו תוך 24 שעות, ואז שנו אותה למשהו שתזכרו בפרופיל ← שינוי סיסמה. עד שתשתמשו בה, הסיסמה הקודמת ממשיכה לעבוד. אם לא ביקשתם איפוס, אפשר פשוט להתעלם מהמייל הזה."),
                "סיסמה חדשה\r\n\r\nהסיסמה הזמנית שלך: " + password + "\r\n\r\nהיכנס איתה תוך 24 שעות ושנה אותה בפרופיל > שינוי סיסמה. עד אז הסיסמה הקודמת ממשיכה לעבוד.");
        }

        private static void Send(string toEmail, string subject, string html, string text)
        {
            if (Mode == "file") { WriteToOutbox(toEmail, subject, html); return; }

            string user = ConfigurationManager.AppSettings["Smtp.User"];
            string pass = ConfigurationManager.AppSettings["Smtp.Password"];
            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                throw new InvalidOperationException("SMTP credentials are missing. Create WebAPI/Secrets.config from Secrets.config.example.");

            using (var client = new SmtpClient("smtp.gmail.com", 587)
            {
                EnableSsl = true,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(user, pass),
                Timeout = 15000
            })
            using (var message = new MailMessage())
            {
                message.From = new MailAddress(user, "Fantasy League צ'כונה", Encoding.UTF8);
                message.To.Add(new MailAddress(toEmail));
                message.Subject = subject;
                message.SubjectEncoding = Encoding.UTF8;
                message.BodyEncoding = Encoding.UTF8;

                message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(text, Encoding.UTF8, MediaTypeNames.Text.Plain));
                var htmlView = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html);
                string logo = HttpContext.Current.Server.MapPath("~/Content/email-logo.png");
                if (File.Exists(logo))
                    htmlView.LinkedResources.Add(new LinkedResource(logo, "image/png") { ContentId = "logo", TransferEncoding = TransferEncoding.Base64 });
                message.AlternateViews.Add(htmlView);
                client.Send(message);
            }
        }

        private static void WriteToOutbox(string toEmail, string subject, string html)
        {
            string dir = HttpContext.Current.Server.MapPath("~/App_Data/outbox");
            Directory.CreateDirectory(dir);
            // cid: images cannot resolve from a file on disk, so point the logo at the local file
            string logo = new Uri(HttpContext.Current.Server.MapPath("~/Content/email-logo.png")).AbsoluteUri;
            string safe = string.Concat(toEmail.Split(Path.GetInvalidFileNameChars()));
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "_" + safe + ".html";
            File.WriteAllText(Path.Combine(dir, name),
                "<!-- To: " + toEmail + " | Subject: " + subject + " -->\r\n" + html.Replace("cid:logo", logo), new UTF8Encoding(true));
        }
    }

    /// <summary>One shared, table based RTL layout (works in Gmail/Outlook/Apple Mail) with the app's colours.</summary>
    public static class EmailTemplates
    {
        private const string Navy = "#0A2540", Coral = "#C8422C", Soft = "#F3F6FA", Muted = "#4F6378";

        public static string Code(string value)
        {
            return "<div style=\"direction:ltr;text-align:center;margin:24px 0;\"><span style=\"display:inline-block;background:" + Soft +
                   ";border:2px dashed " + Coral + ";border-radius:14px;padding:16px 28px;font:700 32px/1.2 Consolas,Menlo,monospace;letter-spacing:6px;color:" +
                   Navy + ";\">" + WebUtility.HtmlEncode(value) + "</span></div>";
        }

        public static string Layout(string title, string intro, string highlight, string footnote)
        {
            return "<!DOCTYPE html><html lang=\"he\" dir=\"rtl\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
                   "<title>" + WebUtility.HtmlEncode(title) + "</title></head>" +
                   "<body style=\"margin:0;padding:0;background:" + Soft + ";\">" +
                   "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:" + Soft + ";padding:24px 12px;\"><tr><td align=\"center\">" +
                   "<table role=\"presentation\" width=\"520\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:520px;width:100%;background:#ffffff;border-radius:20px;overflow:hidden;direction:rtl;font-family:Arial,Helvetica,sans-serif;\">" +
                   "<tr><td align=\"center\" style=\"background:" + Navy + ";padding:28px 16px;\"><img src=\"cid:logo\" width=\"96\" alt=\"Fantasy League צ'כונה\" style=\"display:block;border:0;\"></td></tr>" +
                   "<tr><td style=\"padding:28px 28px 8px;text-align:right;\">" +
                   "<h1 style=\"margin:0 0 12px;font-size:24px;color:" + Navy + ";\">" + WebUtility.HtmlEncode(title) + "</h1>" +
                   "<p style=\"margin:0;font-size:16px;line-height:1.6;color:#0B1B2B;\">" + WebUtility.HtmlEncode(intro) + "</p>" + highlight + "</td></tr>" +
                   "<tr><td style=\"padding:0 28px 28px;text-align:right;\"><p style=\"margin:0;font-size:14px;line-height:1.6;color:" + Muted + ";\">" + WebUtility.HtmlEncode(footnote) + "</p></td></tr>" +
                   "<tr><td align=\"center\" style=\"background:" + Soft + ";padding:16px;font-size:12px;color:" + Muted + ";\">Fantasy League צ'כונה · fantasyleaguehood@gmail.com</td></tr>" +
                   "</table></td></tr></table></body></html>";
        }
    }
}

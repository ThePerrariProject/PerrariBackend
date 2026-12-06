using System.Net;

namespace Perrari.Application.Common;

/// <summary>Plantilla del correo de recuperación (texto plano y HTML).</summary>
public static class PasswordResetEmail
{
    public const string Subject = "Restablece tu contraseña de Perrari";

    public static (string Subject, string Html, string Text) Build(string username, string link, int minutes)
    {
        var text =
            $"Hola {username},\n\n" +
            "Recibimos una solicitud para restablecer la contraseña de tu cuenta de Perrari.\n" +
            $"Abre este enlace para elegir una nueva (vence en {minutes} minutos y solo sirve una vez):\n\n" +
            $"{link}\n\n" +
            "Si no lo solicitaste, ignora este correo: tu contraseña no cambiará.\n\n" +
            "Perrari";

        var name = WebUtility.HtmlEncode(username);
        var href = WebUtility.HtmlEncode(link);

        var html =
            "<!doctype html><html lang=\"es\"><body style=\"margin:0;padding:24px;background:#f4f4f5;font-family:Arial,Helvetica,sans-serif;color:#1c1c1e\">" +
            "<div style=\"max-width:480px;margin:0 auto;background:#ffffff;border-radius:8px;padding:32px\">" +
            "<h1 style=\"margin:0 0 16px;font-size:20px;color:#b3111f\">Perrari</h1>" +
            $"<p style=\"margin:0 0 12px\">Hola {name},</p>" +
            "<p style=\"margin:0 0 20px;line-height:1.5\">Recibimos una solicitud para restablecer la contraseña de tu cuenta.</p>" +
            $"<p style=\"margin:0 0 24px\"><a href=\"{href}\" style=\"display:inline-block;background:#b3111f;color:#ffffff;text-decoration:none;padding:12px 20px;border-radius:6px;font-weight:bold\">Elegir nueva contraseña</a></p>" +
            $"<p style=\"margin:0 0 12px;font-size:13px;color:#555\">El enlace vence en {minutes} minutos y solo sirve una vez. Si el botón no funciona, copia esta dirección en tu navegador:</p>" +
            $"<p style=\"margin:0 0 20px;font-size:12px;word-break:break-all;color:#555\">{href}</p>" +
            "<p style=\"margin:0;font-size:13px;color:#555\">Si no lo solicitaste, ignora este correo: tu contraseña no cambiará.</p>" +
            "</div></body></html>";

        return (Subject, html, text);
    }
}

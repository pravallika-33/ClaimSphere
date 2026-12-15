namespace ClaimSphere.Api.Services.Messages;

// "Email" settings. By default mail goes to Mailpit, a local test inbox (localhost:1025, read at
// http://localhost:8025). For real delivery, point Host/Port/UseSsl at a mail server and put
// User/Password in user-secrets.
public class EmailOptions
{
    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public bool UseSsl { get; set; }
    public string? User { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "ClaimSphere <no-reply@claimsphere.test>";
    public string AppBaseUrl { get; set; } = "http://localhost:5173";
}

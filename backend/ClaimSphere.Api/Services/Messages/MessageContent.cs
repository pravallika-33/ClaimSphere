namespace ClaimSphere.Api.Services.Messages;

// What a customer message says, in parts the app and the email both lay out: a heading, an
// optional highlighted line (good / bad / warn), paragraphs, label-value facts, bullet points,
// one button and a small note. Plain text only; each side escapes it when drawing.
public record MessageContent(
    string Subject,
    string Preview,
    string Heading,
    MessageHighlight? Highlight = null,
    List<string>? Paragraphs = null,
    List<MessageFact>? Facts = null,
    List<string>? Bullets = null,
    string? ButtonLabel = null,
    string? ButtonPath = null,
    string? Note = null,
    string? BigNumber = null);

public record MessageHighlight(string Tone, string Text);

public record MessageFact(string Label, string Value);

using Morgana.Contracts;

namespace Cauldron.Blazor.Messages;

/// <summary>Two facing pages of the book: Morgana's answers on the left and the visitor's words on the right.</summary>
/// <param name="Asked">What the visitor said to open these pages; null on the first ones, which Morgana opens herself.</param>
/// <param name="Replies">Everything Morgana and her agents answered, in order, the typing indicator and error lines included.</param>
/// <param name="Answer">What the visitor said next, which opened the following pages; null on the latest ones.</param>
/// <param name="Card">The card shown on these pages, the latest when there are several; null when there is none.</param>
public record Spread(ChatMessage? Asked, List<ChatMessage> Replies, ChatMessage? Answer, RichCard? Card);
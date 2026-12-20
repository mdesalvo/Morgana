using System.Text.Json;
using Microsoft.Extensions.AI;
using Morgana.Contracts;

namespace Morgana.AI.Extensions;

/// <summary>Writes and reads the properties that Morgana stamps on a chat message, whether the message is in memory or was read back from the record.</summary>
internal static class ChatMessageExtensions
{
    extension(ChatMessage chatMessage)
    {
        /// <summary>Stamps the message as the answer of its turn, with the text, the buttons and the card that the channel is given.</summary>
        public void StampDeliveredAnswer(string deliveredText, List<QuickReply>? deliveredQuickReplies, RichCard? deliveredRichCard)
        {
            // The transcript shows the stamped message as the one the user read, in the words the channel received.
            chatMessage.AdditionalProperties ??= new AdditionalPropertiesDictionary();
            chatMessage.AdditionalProperties[Constants.MessageProperties.UserFacing] = true;
            chatMessage.AdditionalProperties[Constants.MessageProperties.TurnText] = deliveredText;

            // Without its buttons a reloaded page would open on an answer that offers nothing to press.
            if (deliveredQuickReplies is { Count: > 0 })
                chatMessage.AdditionalProperties[Constants.MessageProperties.TurnQuickReplies] =
                    JsonSerializer.Serialize(deliveredQuickReplies, Records.DefaultJsonSerializerOptions);

            // A card lives nowhere else in the record: its text is not in the answer's.
            if (deliveredRichCard is not null)
                chatMessage.AdditionalProperties[Constants.MessageProperties.TurnRichCard] =
                    JsonSerializer.Serialize(deliveredRichCard, Records.DefaultJsonSerializerOptions);
        }

        /// <summary>Text of a stamped property, <c>null</c> when the property is absent or is not text.</summary>
        public string? ReadTextProperty(string propertyKey)
        {
            // Absent on a message that was never stamped with this property, which is the case of every user turn.
            if (chatMessage.AdditionalProperties?.TryGetValue(propertyKey, out object? propertyValue) != true)
                return null;

            // A session still in memory hands back what was stored while one read back from the record
            // hands back JSON. Anything else is treated as absent rather than trusted, so the caller
            // stays on its own path instead of acting on a value nobody wrote.
            return propertyValue switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
                _ => null
            };
        }
    }
}
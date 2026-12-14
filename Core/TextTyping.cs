namespace CopyPasta;

internal static class TextTyping
{
    public static async Task TypeAsync(string text, int delayMs, CancellationToken cancellationToken, IProgress<int>? progress, Action<char> typeCharacter)
    {
        for (var i = 0; i < text.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var character = text[i];
            if (character == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                character = '\n';
            }

            typeCharacter(character);
            progress?.Report(i + 1);

            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }
        }
    }
}

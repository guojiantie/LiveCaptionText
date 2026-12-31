using System;
using System.Text;

internal sealed class CaptionTranscript
{
    readonly StringBuilder completed = new StringBuilder();
    string current = "";
    int skip;

    public void Observe(string value, bool baseline = false)
    {
        if (baseline)
        {
            current = value;
            skip = value.Length;
            return;
        }
        if (value.Length == 0 || value == current) return;
        if (current.Length == 0)
        {
            current = value;
            return;
        }

        int prefix = 0;
        int sharedLimit = Math.Min(value.Length, current.Length);
        while (prefix < sharedLimit && value[prefix] == current[prefix]) prefix++;
        if (prefix == current.Length)
        {
            current = value;
            return;
        }

        int overlap = sharedLimit;
        while (overlap > 0)
        {
            int start = current.Length - overlap;
            if ((start == 0 || !IsLatinWordCharacter(current[start - 1]) || !IsLatinWordCharacter(current[start])) &&
                String.CompareOrdinal(current, start, value, 0, overlap) == 0)
                break;
            overlap--;
        }
        if (overlap > 0)
        {
            int advance = current.Length - overlap;
            AppendPrefix(advance);
            skip = Math.Max(0, skip - advance);
        }
        else if (prefix >= 4 && prefix * 2 >= sharedLimit)
        {
            // Live Captions can revise the end of its current recognition hypothesis.
            skip = Math.Min(skip, value.Length);
        }
        else
        {
            AppendPrefix(current.Length);
            if (completed.Length > 0) completed.AppendLine();
            skip = 0;
        }
        current = value;
    }

    void AppendPrefix(int length)
    {
        if (length > skip) completed.Append(current, skip, length - skip);
    }

    static bool IsLatinWordCharacter(char value)
    {
        return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z') ||
            (value >= '0' && value <= '9') || value == '\'' || value == '’';
    }

    public string GetText()
    {
        return completed.ToString() + current.Substring(skip);
    }

    public string GetTail(int length)
    {
        int pendingLength = current.Length - skip;
        if (pendingLength >= length) return current.Substring(current.Length - length);
        int start = Math.Max(0, completed.Length - (length - pendingLength));
        return completed.ToString(start, completed.Length - start) + current.Substring(skip);
    }
}

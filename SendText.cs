using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

internal static class SendText
{
    const int ChannelCapacity = 108;
    const int FastBatchSize = 12;

    internal static List<string> Split(string value)
    {
        var result = new List<string>();
        string normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (index > 0) result.Add("\n");
            TextElementEnumerator items = StringInfo.GetTextElementEnumerator(lines[index]);
            while (items.MoveNext())
            {
                string item = items.GetTextElement();
                if (item.Length > ChannelCapacity)
                    throw new ArgumentException("One text element exceeds the prototype limit.");
                result.Add(item);
            }
        }
        return result;
    }

    internal static string NextBatch(List<string> parts, int offset, bool fast, out int units)
    {
        units = 1;
        string first = parts[offset];
        if (!fast || first == "\n") return first;

        var batch = new StringBuilder(first);
        while (units < FastBatchSize && offset + units < parts.Count)
        {
            string next = parts[offset + units];
            if (next == "\n" || batch.Length + next.Length > ChannelCapacity) break;
            batch.Append(next);
            units++;
        }
        return batch.ToString();
    }
}

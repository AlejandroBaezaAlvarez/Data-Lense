using UnityEngine;
using TMPro;

public static class SuggestionUtils
{
    public static string GetCurrentTerm(string full, out int termStart)
    {
        if (string.IsNullOrEmpty(full))
        {
            termStart = 0;
            return "";
        }
        int lastComma = full.LastIndexOf(',');
        termStart = lastComma + 1;
        return full.Substring(termStart);
    }

    // Accepts a suggestion: replaces current term with 'col' WITHOUT trailing comma.
    // Leaves pendingComma = true so comma is only added when user continues typing.
    public static void ApplySuggestion(TMP_InputField input, string col, out bool pendingComma, out string commaBase)
    {
        string full = input.text ?? "";
        GetCurrentTerm(full, out int termStart);
        commaBase = full.Substring(0, termStart) + col;
        input.text = commaBase;
        input.caretPosition = commaBase.Length;
        pendingComma = true;
    }

    // Call from input's onValueChanged. Returns text to use for refreshing suggestions.
    // 'suppressChange' must be a visualizer flag: set to true while programmatically rewriting text
    // to ignore the re-entrant call from TMP itself.
    public static string OnInputChanged(TMP_InputField input, ref bool pendingComma, ref string commaBase,
        ref bool suppressChange, string value, System.Action<string> refresh)
    {
        if (suppressChange) return value;
        if (pendingComma)
        {
            if (value.Length > commaBase.Length)
            {
                string typed = value.Substring(commaBase.Length);
                suppressChange = true;
                input.text = commaBase + ", " + typed;
                input.caretPosition = input.text.Length;
                suppressChange = false;
                pendingComma = false;
                refresh(input.text);
                return input.text;
            }
            pendingComma = false;
        }
        refresh(value);
        return value;
    }
}

namespace VrTableManager.Services;

/// <summary>Reading a table's VBScript.</summary>
public static class ScriptText
{
    /// <summary>
    /// The script with its comments blanked out, line breaks and the length of every line kept (so a position in
    /// it is the same position in the script): from a <c>'</c> outside a string, or a <c>Rem</c> starting a
    /// statement, to the end of the line.
    /// </summary>
    public static string WithoutComments(string script)
    {
        var chars = script.ToCharArray();
        var inString = false;
        var statementStart = true; // at a line's or a statement's (after ':') start, spaces aside
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c is '\r' or '\n')
            {
                inString = false; // VBScript strings don't run across lines
                statementStart = true;
                continue;
            }
            if (inString)
            {
                inString = c != '"';
                continue;
            }
            var comment =
                c == '\''
                || statementStart
                    && (c is 'R' or 'r')
                    && i + 2 < chars.Length
                    && string.Equals(
                        new string(chars, i, 3),
                        "Rem",
                        StringComparison.OrdinalIgnoreCase
                    )
                    && (
                        i + 3 == chars.Length
                        || !char.IsLetterOrDigit(chars[i + 3]) && chars[i + 3] != '_'
                    );
            if (comment)
            {
                for (; i < chars.Length && chars[i] is not ('\r' or '\n'); i++)
                {
                    chars[i] = ' ';
                }
                i--;
                continue;
            }
            if (c == '"')
            {
                inString = true;
            }
            if (!char.IsWhiteSpace(c))
            {
                statementStart = c == ':';
            }
        }
        return new string(chars);
    }
}

using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Exchange;

/// <summary>Preserves the original STEP name while normalizing one exact relationship grammar.</summary>
internal static class StepReadCompatibility
{
    private const string BaseName = "REPRESENTATION_RELATIONSHIP";
    private const string DerivedName = "SHAPE_REPRESENTATION_RELATIONSHIP";
    private enum TokenKind { Symbol, Name, Reference, String }
    private readonly record struct Token(TokenKind Kind, int Begin, int End);
    internal readonly record struct NormalizedInput(byte[] Bytes, long RewrittenRecords);

    internal static IFSelect_ReturnStatus ReadFile(STEPControl_Reader reader, string originalPath,
        DESTEP_Parameters parameters)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(originalPath); }
        catch (IOException) { return reader.ReadFile(originalPath, parameters); }
        catch (UnauthorizedAccessException) { return reader.ReadFile(originalPath, parameters); }
        NormalizedInput input = Normalize(bytes);
        if (input.RewrittenRecords == 0) return reader.ReadFile(originalPath, parameters);
        using var stream = new NativeMemoryStream();
        stream.Reset(input.Bytes);
        // The original path remains WS()->LoadedFile() and the base for external references.
        return reader.ReadStream(originalPath, parameters, stream);
    }

    internal static IFSelect_ReturnStatus ReadFile(STEPControl_Reader reader, string originalPath)
    {
        using var parameters = new DESTEP_Parameters();
        parameters.InitFromStatic();
        return ReadFile(reader, originalPath, parameters);
    }

    internal static NormalizedInput Normalize(byte[] original)
    {
        using var output = new MemoryStream();
        int statement = 0, cursor = 0, copied = 0;
        long rewritten = 0;
        Span<Token> tokens = stackalloc Token[18];
        while (cursor < original.Length)
        {
            if (original[cursor] == '\'')
            {
                if (!SkipQuoted(original, ref cursor)) return new(original, 0);
                continue;
            }
            if (StartsComment(original, cursor))
            {
                if (!SkipComment(original, ref cursor)) return new(original, 0);
                continue;
            }
            if (original[cursor++] != ';') continue;
            ReadOnlySpan<byte> body = original.AsSpan(statement, cursor - statement);
            if (body.IndexOf("REPRESENTATION_RELATIONSHIP"u8) >= 0 &&
                body.IndexOf("SHAPE_REPRESENTATION_RELATIONSHIP"u8) >= 0 && Match(body, tokens))
            {
                Replace(output, original, statement, tokens[2], [], ref copied);
                Replace(output, original, statement, tokens[3], "SHAPE_REPRESENTATION_RELATIONSHIP"u8, ref copied);
                for (int index = 13; index <= 16; index++)
                    Replace(output, original, statement, tokens[index], [], ref copied);
                rewritten++;
            }
            statement = cursor;
        }
        int trailing = statement;
        while (trailing < original.Length)
        {
            if (IsSpace(original[trailing])) { trailing++; continue; }
            if (StartsComment(original, trailing))
            {
                if (!SkipComment(original, ref trailing)) return new(original, 0);
                continue;
            }
            return new(original, 0);
        }
        if (rewritten == 0) return new(original, 0);
        output.Write(original.AsSpan(copied));
        return new(output.ToArray(), rewritten);
    }

    private static void Replace(MemoryStream output, byte[] original, int statement, Token token,
        ReadOnlySpan<byte> replacement, ref int copied)
    {
        int begin = statement + token.Begin;
        output.Write(original.AsSpan(copied, begin - copied));
        output.Write(replacement);
        copied = statement + token.End;
    }

    private static bool Match(ReadOnlySpan<byte> statement, Span<Token> tokens)
    {
        int cursor = 0;
        for (int index = 0; index < tokens.Length; index++)
            if (!Next(statement, ref cursor, out tokens[index])) return false;
        if (Next(statement, ref cursor, out _)) return false;
        return tokens[0].Kind == TokenKind.Reference && Symbol(statement, tokens[1], '=') &&
            Symbol(statement, tokens[2], '(') && Name(statement, tokens[3], BaseName) &&
            Symbol(statement, tokens[4], '(') && tokens[5].Kind == TokenKind.String &&
            Symbol(statement, tokens[6], ',') && tokens[7].Kind == TokenKind.String &&
            Symbol(statement, tokens[8], ',') && tokens[9].Kind == TokenKind.Reference &&
            Symbol(statement, tokens[10], ',') && tokens[11].Kind == TokenKind.Reference &&
            Symbol(statement, tokens[12], ')') && Name(statement, tokens[13], DerivedName) &&
            Symbol(statement, tokens[14], '(') && Symbol(statement, tokens[15], ')') &&
            Symbol(statement, tokens[16], ')') && Symbol(statement, tokens[17], ';');
    }

    private static bool Symbol(ReadOnlySpan<byte> text, Token token, char symbol) =>
        token.Kind == TokenKind.Symbol && token.End == token.Begin + 1 && text[token.Begin] == symbol;

    private static bool Name(ReadOnlySpan<byte> text, Token token, string name)
    {
        if (token.Kind != TokenKind.Name || token.End - token.Begin != name.Length) return false;
        for (int index = 0; index < name.Length; index++)
            if (text[token.Begin + index] != name[index]) return false;
        return true;
    }

    private static bool Next(ReadOnlySpan<byte> text, ref int cursor, out Token token)
    {
        token = default;
        while (cursor < text.Length)
        {
            if (IsSpace(text[cursor])) { cursor++; continue; }
            if (StartsComment(text, cursor))
            {
                if (!SkipComment(text, ref cursor)) return false;
                continue;
            }
            break;
        }
        if (cursor == text.Length) return false;
        int begin = cursor;
        TokenKind kind = TokenKind.Symbol;
        if (text[cursor] == '\'')
        {
            if (!SkipQuoted(text, ref cursor)) return false;
            kind = TokenKind.String;
        }
        else if (text[cursor] == '#')
        {
            cursor++;
            while (cursor < text.Length && IsDigit(text[cursor])) cursor++;
            if (cursor > begin + 1) kind = TokenKind.Reference;
        }
        else if (IsLetter(text[cursor]))
        {
            do { cursor++; }
            while (cursor < text.Length && (IsLetter(text[cursor]) || IsDigit(text[cursor]) || text[cursor] == '_'));
            kind = TokenKind.Name;
        }
        else cursor++;
        token = new(kind, begin, cursor);
        return true;
    }

    private static bool SkipQuoted(ReadOnlySpan<byte> text, ref int cursor)
    {
        cursor++;
        while (cursor < text.Length)
        {
            if (text[cursor++] != '\'') continue;
            if (cursor < text.Length && text[cursor] == '\'') { cursor++; continue; }
            return true;
        }
        return false;
    }

    private static bool SkipComment(ReadOnlySpan<byte> text, ref int cursor)
    {
        int end = text[(cursor + 2)..].IndexOf("*/"u8);
        if (end < 0) return false;
        cursor += end + 4;
        return true;
    }

    private static bool StartsComment(ReadOnlySpan<byte> text, int cursor) =>
        cursor + 1 < text.Length && text[cursor] == '/' && text[cursor + 1] == '*';
    private static bool IsSpace(byte value) => value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\f';
    private static bool IsDigit(byte value) => value is >= (byte)'0' and <= (byte)'9';
    private static bool IsLetter(byte value) => value is >= (byte)'A' and <= (byte)'Z';
}

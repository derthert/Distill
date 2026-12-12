using System.Text;

namespace Distill.Readers;

/// <summary>A small RTF parser: groups, control words, paragraphs, tables, lists and outline-level headings.</summary>
internal sealed class RtfReader
{
    // Groups whose text is not document content
    private static readonly HashSet<string> SkippedDestinations = new()
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "header", "headerl", "headerr", "headerf",
        "footer", "footerl", "footerr", "footerf", "footnote", "fldinst", "xmlnstbl", "listtable", "listoverridetable",
        "rsidtbl", "generator", "themedata", "colorschememapping", "datastore", "latentstyles", "pgdsctbl", "revtbl",
        "mmathPr", "shpinst", "nonshppict", "listtext", "pntext", "pnseclvl", "bkmkstart", "bkmkend", "filetbl", "falt",
    };

    private sealed class State
    {
        public bool Skip, Bold, Italic;
        public int UnicodeSkip = 1;
        public State Copy() => (State)MemberwiseClone();
    }

    private readonly string _rtf;
    private readonly List<Block> _blocks = new();
    private readonly List<Inline.Span> _spans = new();
    private readonly List<byte> _bytes = new();
    private readonly List<string> _cells = new();
    private readonly List<IReadOnlyList<string>> _rows = new();
    private readonly StringBuilder _cell = new();
    private Encoding _encoding;
    private int _pos;
    private int? _outlineLevel;
    private int? _listDepth;
    private bool _inTable;

    static RtfReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private RtfReader(string rtf)
    {
        _rtf = rtf;
        _encoding = Encoding.GetEncoding(1252);
    }

    public static DistilledDocument Read(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.Latin1, leaveOpen: true);
        var parser = new RtfReader(reader.ReadToEnd());
        parser.Parse();
        return new DistilledDocument(SourceFormat.Rtf, parser._blocks);
    }

    private void Parse()
    {
        var stack = new Stack<State>();
        var state = new State();
        int pendingSkip = 0;

        while (_pos < _rtf.Length)
        {
            char c = _rtf[_pos++];
            switch (c)
            {
                case '{':
                    FlushBytes(state);
                    stack.Push(state);
                    state = state.Copy();
                    break;
                case '}':
                    FlushBytes(state);
                    if (stack.Count > 0) state = stack.Pop();
                    break;
                case '\\':
                    ControlWord(ref state, ref pendingSkip);
                    break;
                case '\r' or '\n':
                    break;
                default:
                    if (pendingSkip > 0) { pendingSkip--; break; }
                    FlushBytes(state);
                    Append(state, c.ToString());
                    break;
            }
        }
        FlushBytes(state);
        EndParagraph();
        FlushTable();
    }

    private void ControlWord(ref State state, ref int pendingSkip)
    {
        if (_pos >= _rtf.Length) return;
        char c = _rtf[_pos];

        if (!char.IsAsciiLetter(c))
        {
            _pos++;
            switch (c)
            {
                case '\'' when _pos + 2 <= _rtf.Length:
                    if (pendingSkip > 0) { pendingSkip--; _pos += 2; break; }
                    if (byte.TryParse(_rtf.AsSpan(_pos, 2), System.Globalization.NumberStyles.HexNumber, null, out var b) && !state.Skip) _bytes.Add(b);
                    _pos += 2;
                    break;
                case '*':
                    state.Skip = true;
                    break;
                case '~':
                    Append(state, " ");
                    break;
                case '_':
                    Append(state, "-");
                    break;
                case '\\' or '{' or '}':
                    FlushBytes(state);
                    Append(state, c.ToString());
                    break;
                case '\r' or '\n':
                    EndParagraph();
                    break;
            }
            return;
        }

        int start = _pos;
        while (_pos < _rtf.Length && char.IsAsciiLetter(_rtf[_pos])) _pos++;
        var word = _rtf[start.._pos];

        int? param = null;
        int numberStart = _pos;
        if (_pos < _rtf.Length && (_rtf[_pos] == '-' || char.IsAsciiDigit(_rtf[_pos])))
        {
            _pos++;
            while (_pos < _rtf.Length && char.IsAsciiDigit(_rtf[_pos])) _pos++;
            if (int.TryParse(_rtf.AsSpan(numberStart, _pos - numberStart), out var n)) param = n;
        }
        if (_pos < _rtf.Length && _rtf[_pos] == ' ') _pos++;

        if (word != "u" && word != "'") FlushBytes(state);
        if (SkippedDestinations.Contains(word)) { state.Skip = true; return; }

        switch (word)
        {
            case "par" or "sect" or "page": EndParagraph(); break;
            case "pard": EndParagraph(); _outlineLevel = null; _listDepth = null; _inTable = false; break;
            case "plain": state.Bold = state.Italic = false; break;
            case "b": state.Bold = param != 0; break;
            case "i": state.Italic = param != 0; break;
            case "tab" or "line": Append(state, " "); break;
            case "emdash": Append(state, "\u2014"); break;
            case "endash": Append(state, "\u2013"); break;
            case "bullet": Append(state, "\u2022"); break;
            case "lquote" or "rquote": Append(state, "'"); break;
            case "ldblquote": Append(state, "\u201C"); break;
            case "rdblquote": Append(state, "\u201D"); break;
            case "uc": state.UnicodeSkip = param ?? 1; break;
            case "u" when param is { } code:
                Append(state, ((char)(code < 0 ? code + 65536 : code)).ToString());
                pendingSkip = state.UnicodeSkip;
                break;
            case "ansicpg" when param is { } page:
                try { _encoding = Encoding.GetEncoding(page); } catch (ArgumentException) { }
                break;
            case "outlinelevel": _outlineLevel = param; break;
            case "ls": _listDepth ??= 0; break;
            case "ilvl": _listDepth = param ?? 0; break;
            case "intbl": _inTable = true; break;
            case "cell" or "nestcell": EndCell(); break;
            case "row" or "nestrow": EndRow(); break;
        }
    }

    private void Append(State state, string text)
    {
        if (!state.Skip) _spans.Add(new Inline.Span(text, state.Bold, state.Italic));
    }

    private void FlushBytes(State state)
    {
        if (_bytes.Count == 0) return;
        Append(state, _encoding.GetString(_bytes.ToArray()));
        _bytes.Clear();
    }

    private void EndParagraph()
    {
        var text = Inline.Normalize(Inline.Render(_spans));
        _spans.Clear();

        if (_inTable)
        {
            if (text.Length > 0) _cell.Append(_cell.Length > 0 ? " " : "").Append(text);
            return;
        }

        FlushTable();
        if (text.Length == 0) return;

        if (_outlineLevel is { } level && level < 9) _blocks.Add(new Heading(Math.Min(level + 1, 6), Inline.StripEmphasis(text)));
        else if (_listDepth is { } depth) _blocks.Add(ListItem(text, depth));
        else _blocks.Add(new Paragraph(text));
    }

    private static ListItem ListItem(string text, int depth)
    {
        // Older writers put the bullet or number into the text itself
        var trimmed = text.TrimStart('\u2022', '\u00B7', '-', ' ');
        bool ordered = text.Length > 0 && char.IsAsciiDigit(text[0]);
        if (ordered) trimmed = text.SkipWhile(ch => char.IsAsciiDigit(ch) || ch is '.' or ')').Aggregate("", (s, ch) => s + ch).Trim();
        return new ListItem(trimmed, depth, ordered);
    }

    private void EndCell()
    {
        var text = Inline.Normalize(Inline.Render(_spans));
        _spans.Clear();
        if (text.Length > 0) _cell.Append(_cell.Length > 0 ? " " : "").Append(text);
        _cells.Add(_cell.ToString());
        _cell.Clear();
    }

    private void EndRow()
    {
        if (_cells.Any(c => c.Length > 0)) _rows.Add(_cells.ToList());
        _cells.Clear();
    }

    private void FlushTable()
    {
        if (_cells.Count > 0) EndRow();
        if (_rows.Count == 0) return;
        _blocks.Add(_rows.Max(r => r.Count) == 1 ? new Paragraph(string.Join(" ", _rows.Select(r => r[0]))) : new Table(_rows.ToList()));
        _rows.Clear();
    }
}

using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace aberaTech.Server.Playbook;

/// <summary>
/// The sample `make up` and `make e2e` read: the five pages production
/// reads, each in the shape of its production page. The counts, block
/// kinds, nesting, text and title lengths, columns, and file kinds and
/// sizes were measured on the owner's Notion on 2026-12-14 with the
/// read-only preview key. Every word is made up by <see cref="Prose"/>.
/// Train as you fight (abera-standards, data): a fixture of two weeks hid
/// what 41 weeks do to the page.
/// </summary>
public sealed partial class FakeNotion
{
    /// <summary>
    /// The playbook, the fitness lessons, the marksmanship plan with its
    /// log, and the career plan. Lists page 100 at a time, as Notion's do. The root is
    /// <see cref="SampleRoot"/>.
    /// </summary>
    public static FakeNotion Sample()
    {
        var notion = new FakeNotion { PageSize = 100 };
        var root = SamplePlaybook(notion);
        SampleLessonsPage(notion);
        SampleMarksmanshipPlan(notion);
        SampleCareer(notion);

        if (root != SampleRoot) throw new InvalidOperationException("The sample's root is always the first id.");
        if (notion._ids >= 0x0000a3c0) throw new InvalidOperationException("The sample's ids ran into its fixed ones.");
        return notion;
    }

    /// <summary>The first heading of the playbook, which the tests find.</summary>
    public const string SampleRootHeading = "How we work";

    /// <summary>The playbook's one subpage.</summary>
    public const string SampleRootSubpage = "Running a small team: meetings, counseling, and a weekly rhythm too";

    /// <summary>
    /// Production's playbook: six sections of lists, five Office files with
    /// captions, and one long subpage of headings and nested lists under a
    /// table of contents. No database.
    /// </summary>
    private static string SamplePlaybook(FakeNotion notion)
    {
        var write = new Writer(notion, new Prose(1));
        var prose = write.Prose;
        var root = notion.Page("Field notes for team leaders");

        int[] bullets = [5, 0, 6, 0, 8, 7];
        int[] numbered = [0, 7, 0, 7, 0, 0];
        var item = 0;
        for (var section = 0; section < bullets.Length; section++)
        {
            if (section == 0) write.Heading(root, 2, SampleRootHeading);
            else write.Heading(root, 2, prose.Length(3, 16, 42));
            for (var i = 0; i < numbered[section]; i++, item++) write.Item(root, "numbered_list_item", prose.Length(36, 57, 161));
            for (var i = 0; i < bullets[section]; i++, item++)
            {
                write.Item(root, "bulleted_list_item", prose.Length(34, 118, 247), links: item is 10 or 30 ? 1 : 0);
            }
        }

        foreach (var (name, size, caption) in new[]
                 {
                     ("meeting-notes-template.docx", 122_277, 158), ("memo-template.dotx", 411_906, 133),
                     ("weekly-update.docx", 27_183, 26), ("after-action-review.docx", 24_137, 153),
                     ("team-brief.pptx", 177_134, 247)
                 })
        {
            notion.File(root, "file", name, OfficeType(name), () => Filler(size, "PK\u0003\u0004", name),
                new JsonArray(Run(prose.Text(caption))));
        }

        var subpage = notion.Page(SampleRootSubpage, root);
        notion.Block(subpage, "table_of_contents", new JsonObject { ["color"] = "default" });
        int[] subheadings = [3, 4, 3, 3];
        var under = 0;
        for (var section = 0; section < subheadings.Length; section++)
        {
            write.Heading(subpage, 2, prose.Length(13, 23, 30));
            if (section < 3) write.Item(subpage, "paragraph", prose.Length(49, 232, 289), bold: 1);
            for (var h = 0; h < subheadings[section]; h++, under++)
            {
                write.Heading(subpage, 3, prose.Length(6, 19, 29));
                for (var i = 0; i < 4; i++)
                {
                    var bullet = write.Item(subpage, "bulleted_list_item", prose.Length(29, 131, 334));
                    if (i > 0) continue;
                    // One nested bullet under each subheading's first, two under two of them: 15 in all.
                    for (var n = 0; n < (under is 2 or 7 ? 2 : 1); n++) write.Item(bullet, "bulleted_list_item", prose.Length(29, 110, 250));
                }
            }
        }

        return root;
    }

    /// <summary>Production's lessons page: one top heading, four sections of paragraphs and lists, links throughout.</summary>
    private static void SampleLessonsPage(FakeNotion notion)
    {
        var write = new Writer(notion, new Prose(2));
        var prose = write.Prose;
        var page = notion.Page("Athlete: fitness plan lessons learned", id: SampleLessons);
        write.Heading(page, 1, "Running");

        int[] paragraphs = [7, 6, 6, 6];
        int[] numbered = [7, 7, 7, 7];
        int[] bullets = [8, 8, 8, 7];
        const int items = 84;
        var item = 0;
        for (var section = 0; section < 4; section++)
        {
            if (section == 0) write.Heading(page, 2, "Treadmill or outdoors, and how to set the incline");
            else write.Heading(page, 2, prose.Length(34, 49, 65));
            int p = paragraphs[section], n = numbered[section], b = bullets[section];
            while (p + n + b > 0)
            {
                if (p-- > 0) write.Item(page, "paragraph", prose.Length(8, 128, 438), Share(18, items, item), Share(29, items, item++));
                if (n-- > 0) write.Item(page, "numbered_list_item", prose.Length(67, 185, 581), Share(18, items, item), Share(29, items, item++));
                if (b-- > 0) write.Item(page, "bulleted_list_item", prose.Length(33, 103, 216), Share(18, items, item), Share(29, items, item++));
                p = Math.Max(p, 0); n = Math.Max(n, 0); b = Math.Max(b, 0);
            }
        }
    }

    /// <summary>The marksmanship plan's title, which the tests find.</summary>
    public const string SampleMarksmanshipTitle = "President's Hundred pistol plan, Camp Perry 2028";

    /// <summary>
    /// Production's marksmanship plan: thirteen sections with ten tables, a
    /// mention, and the training log of five sessions in eighteen columns,
    /// most of them empty on most rows.
    /// </summary>
    private static void SampleMarksmanshipPlan(FakeNotion notion)
    {
        var write = new Writer(notion, new Prose(3));
        var prose = write.Prose;
        var plan = notion.Page(SampleMarksmanshipTitle, id: SampleMarksmanship);

        int[] bullets = [3, 2, 3, 2, 3, 2, 3, 2, 3, 2, 2, 2, 0];
        int[] numbered = [0, 3, 0, 3, 0, 3, 0, 3, 0, 3, 0, 0, 0];
        (int Width, int Rows)[] tables = [(4, 4), (3, 4), (4, 6), (3, 3), (4, 10), (3, 9), (2, 8), (3, 5), (4, 11), (3, 5)];
        const int items = 70;
        var item = 0;
        for (var section = 0; section < bullets.Length; section++)
        {
            write.Heading(plan, 2, section switch { 0 => "Bottom line", 12 => "Training log", _ => prose.Title(prose.Length(7, 17, 40)) });
            for (var i = 0; i < 2; i++, item++)
            {
                if (section == 1 && i == 0)
                {
                    write.Item(plan, "paragraph", prose.Length(6, 102, 395), prefix: Mention(SampleLessons, "Athlete: fitness plan lessons learned"));
                    continue;
                }

                write.Item(plan, "paragraph", prose.Length(6, 102, 395), Share(9, items, item), Share(8, items, item));
            }

            if (section < tables.Length) write.Table(plan, tables[section].Width, tables[section].Rows);
            if (section is 3 or 4) write.Heading(plan, 3, prose.Length(10, 20, 49));
            for (var i = 0; i < numbered[section]; i++, item++) write.Item(plan, "numbered_list_item", prose.Length(47, 79, 177), Share(9, items, item), Share(8, items, item));
            if (section is 3 or 4) write.Heading(plan, 3, prose.Length(10, 20, 49));
            for (var i = 0; i < bullets[section]; i++, item++) write.Item(plan, "bulleted_list_item", prose.Length(41, 157, 558), Share(9, items, item), Share(8, items, item));
        }

        var (log, source) = notion.Database(plan, "Pistol training log");
        void Session(string title, string? date, string type, string course, string? pistol, double? slow, double? timed, double? rapid,
            double? score, double total, double x, double? eic, string notes)
        {
            var columns = new JsonObject
            {
                ["Date"] = date is null ? new JsonObject { ["type"] = "date", ["date"] = null } : Column.Date(date),
                ["Type"] = Column.Select(type),
                ["Phase"] = Column.Select(null),
                ["Course"] = Column.Select(course),
                ["Pistol"] = Column.Select(pistol),
                ["Slow fire"] = Column.Number(slow),
                ["Timed"] = Column.Number(timed),
                ["Rapid"] = Column.Number(rapid),
                ["Score"] = Column.Number(score),
                ["Total"] = new JsonObject { ["type"] = "formula", ["formula"] = new JsonObject { ["type"] = "number", ["number"] = total } },
                ["X"] = Column.Number(x),
                ["Group in"] = Column.Number(null),
                ["Rounds"] = Column.Number(null),
                ["Dry minutes"] = Column.Number(null),
                ["Calls off"] = Column.Number(null),
                ["EIC points"] = Column.Number(eic),
                ["Notes"] = Column.Text(notes)
            };
            notion.Row(log, source, title, columns, titleColumn: "Session");
        }

        Session("Baseline President's course, home range, 25 yards", "2026-11-21", "Baseline", "President's 100", null,
            150, 85, 80, null, 315, 2, null, "Slow fire lost the most. Grip pressure faded after the tenth shot of each string.");
        Session("Dry fire and slow fire at 25 yards, two strings each side", "2026-11-28", "Practice", "Slow fire", "Service pistol",
            92, null, null, null, 92, 1, null, prose.Text(74));
        Session("Timed and rapid fire drills against the clock at the club", "2026-12-05", "Practice", "Timed and rapid", null,
            null, 88, 84, null, 172, 3, null, prose.Text(184));
        Session("Club match, National Match Course, iron sights, no alibis", "2026-12-12", "Match", "National Match Course", "Service pistol",
            178, 181, 176, null, 535, 6, 0, prose.Text(110));
        Session("EIC match, entered at the regional, score to be confirmed by the office", null, "EIC", "EIC", null,
            null, null, null, 251, 251, 4, 4, prose.Text(96));
    }

    /// <summary>The career plan's title, which the tests find.</summary>
    public const string SampleCareerTitle = "Sample career plan, 2026 to 2028";

    /// <summary>
    /// Production's career plan: seven sections, three slides as 2000 by 1500
    /// PNGs of half a megabyte, three decks and two documents with captions,
    /// two tables, and two mentions.
    /// </summary>
    private static void SampleCareer(FakeNotion notion)
    {
        var write = new Writer(notion, new Prose(5));
        var prose = write.Prose;
        var career = notion.Page(SampleCareerTitle, id: SampleCareerPlan);
        const string Deck = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
        const string Document = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

        (string Slide, int SlideSize, string Deck, int DeckSize, int Caption)[] slides =
        [
            ("long-term-plan.png", 582_292, "long-term-plan.pptx", 464_878, 35),
            ("near-term-plan.png", 545_893, "near-term-plan.pptx", 122_416, 52),
            ("assignment-timeline.png", 493_656, "assignment-timeline.pptx", 226_369, 32)
        ];
        int[] bullets = [0, 3, 3, 3, 3, 3, 0];
        const int items = 22;
        var item = 0;
        for (var section = 0; section < 7; section++)
        {
            write.Heading(career, 2, section switch { 0 => "Long-term plan", 1 => "Near-term goals", _ => prose.Title(prose.Length(7, 28, 49)) });
            if (section < slides.Length)
            {
                var (slide, slideSize, deck, deckSize, caption) = slides[section];
                var seed = section;
                notion.File(career, "image", slide, "image/png", () => Slide(2000, 1500, slideSize, seed), new JsonArray(Run(prose.Text(25))));
                notion.File(career, "file", deck, Deck, () => Filler(deckSize, "PK\u0003\u0004", deck), new JsonArray(Run(prose.Text(caption))));
            }

            write.Item(career, "paragraph", prose.Length(77, 167, 266), Share(6, items, item), Share(5, items, item++));
            for (var i = 0; i < bullets[section]; i++, item++)
            {
                if (section == 1 && i < 2)
                {
                    write.Item(career, "bulleted_list_item", prose.Length(39, 135, 418),
                        prefix: i == 0 ? Mention(SampleMarksmanship, SampleMarksmanshipTitle) : Mention(SampleLessons, "Athlete: fitness plan lessons learned"));
                    continue;
                }

                write.Item(career, "bulleted_list_item", prose.Length(39, 135, 418), Share(6, items, item), Share(5, items, item),
                    italic: item == 9, code: item == 15);
            }

            if (section == 4) write.Table(career, 3, 4);
            if (section == 5) write.Table(career, 4, 10);
        }

        notion.File(career, "file", "assignment-preferences.docx", Document, () => Filler(2_425_022, "PK\u0003\u0004", "preferences"), new JsonArray(Run(prose.Text(6))));
        notion.File(career, "file", "education-options.docx", Document, () => Filler(43_717, "PK\u0003\u0004", "education"), new JsonArray(Run(prose.Text(15))));
    }

    /// <summary>How many of <paramref name="total"/> marks the item at <paramref name="index"/> of <paramref name="count"/> carries, so they spread evenly.</summary>
    private static int Share(int total, int count, int index) => total * (index + 1) / count - total * index / count;

    private static string OfficeType(string name) => Path.GetExtension(name) switch
    {
        ".dotx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.template",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        _ => "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
    };

    /// <summary>A file of <paramref name="size"/> bytes that starts as its kind does, then filler.</summary>
    private static byte[] Filler(int size, string header, string seed)
    {
        var body = new byte[size];
        var start = Encoding.ASCII.GetBytes(header + seed + "\n");
        start.AsSpan(0, Math.Min(start.Length, size)).CopyTo(body);
        new Random(seed.Length * 7919 + size).NextBytes(body.AsSpan(Math.Min(start.Length, size)));
        return body;
    }

    /// <summary>
    /// A slide as production's are: a PNG of <paramref name="width"/> by
    /// <paramref name="height"/> that decodes, padded to <paramref name="size"/>
    /// bytes with a private chunk every decoder skips.
    /// </summary>
    private static byte[] Slide(int width, int height, int size, int seed)
    {
        var stride = width * 3 + 1;
        var raw = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var bar = y < 180 ? (31, 56, 100)
                : (y - 320) % 220 is >= 0 and < 60 && y < 1300 ? (200, 210, 225)
                : (255, 255, 255);
            var barEnd = y < 180 ? width : 1400 - seed * 150;
            for (var x = 0; x < width; x++)
            {
                var (r, g, b) = x < barEnd ? bar : (255, 255, 255);
                var at = y * stride + 1 + x * 3;
                raw[at] = (byte)r; raw[at + 1] = (byte)g; raw[at + 2] = (byte)b;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = 2;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        var padding = size - (int)png.Length - 12 - 12;
        if (padding > 0)
        {
            var filler = new byte[padding];
            new Random(seed).NextBytes(filler);
            Chunk(png, "prVt", filler);
        }

        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var typed = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type).CopyTo(typed, 0);
        data.CopyTo(typed, 4);
        png.Write(typed);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(typed));
        png.Write(number);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /// <summary>The CRC-32 a PNG chunk carries.</summary>
    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    /// <summary>Blocks of made-up text at the lengths asked, for the sample's pages.</summary>
    private sealed class Writer(FakeNotion notion, Prose prose)
    {
        public Prose Prose => prose;

        public string Heading(string parent, int level, int length) => Heading(parent, level, prose.Title(length));

        public string Heading(string parent, int level, string text) =>
            notion.Block(parent, $"heading_{level}", new JsonObject { ["rich_text"] = new JsonArray(Run(text)), ["is_toggleable"] = false, ["color"] = "default" });

        public string Item(string parent, string kind, int length, int bold = 0, int links = 0, JsonObject? prefix = null,
            bool italic = false, bool code = false)
        {
            var runs = new JsonArray();
            if (prefix is not null)
            {
                runs.Add(prefix);
                length = Math.Max(3, length - prefix["plain_text"]!.GetValue<string>().Length);
            }

            foreach (var run in prose.Runs(prose.Text(length), bold, links, italic, code)) runs.Add(run);
            return notion.Block(parent, kind, new JsonObject { ["rich_text"] = runs, ["color"] = "default" });
        }

        public string Callout(string parent, int length) => notion.Block(parent, "callout", new JsonObject
        {
            ["rich_text"] = new JsonArray([.. prose.Runs(prose.Text(length), 0, 0, false, false)]),
            ["icon"] = new JsonObject { ["type"] = "emoji", ["emoji"] = "💡" },
            ["color"] = "gray_background"
        });

        /// <summary>A table with a header row, <paramref name="rows"/> rows counting it.</summary>
        public string Table(string parent, int width, int rows)
        {
            var table = notion.Block(parent, "table", new JsonObject { ["table_width"] = width, ["has_column_header"] = true, ["has_row_header"] = false });
            for (var row = 0; row < rows; row++)
            {
                var cells = new JsonArray();
                for (var cell = 0; cell < width; cell++)
                {
                    cells.Add(new JsonArray(Run(row == 0 ? prose.Title(prose.Length(4, 8, 14)) : prose.Text(prose.Length(2, 18, 60)))));
                }

                notion.Block(table, "table_row", new JsonObject { ["cells"] = cells });
            }

            return table;
        }
    }

    /// <summary>Made-up words at the lengths asked, the same every run.</summary>
    private sealed class Prose(int seed)
    {
        private static readonly string[] Words =
        [
            "plan", "week", "block", "base", "easy", "steady", "tempo", "stride", "drill", "form", "pace", "effort",
            "recovery", "rest", "build", "hold", "target", "range", "check", "note", "review", "goal", "standard",
            "habit", "routine", "session", "set", "rep", "load", "volume", "core", "mobility", "warm", "cool",
            "aerobic", "interval", "cadence", "breath", "sleep", "fuel", "water", "log", "score", "group", "sight",
            "trigger", "grip", "stance", "draw", "stage", "string", "match", "record", "brief", "team", "lead",
            "order", "task", "report", "draft", "meeting", "agenda", "decision", "course", "unit", "time", "minute",
            "hour", "day", "month", "year", "first", "second", "third", "next", "last", "short", "long", "light",
            "heavy", "slow", "fast", "even", "clear", "simple", "small", "large", "early", "late", "each", "every",
            "before", "after", "during", "with", "until", "from", "into", "over", "under", "keep", "start",
            "finish", "write", "read", "run", "walk", "swim", "ride", "lift", "track", "trail", "road", "hill",
            "flat", "zone", "heart", "rate", "level", "step", "phase", "test", "result", "trend", "change",
            "the", "a", "and", "of", "to", "in", "on", "for", "at", "by", "it", "is", "then", "when", "this"
        ];

        private readonly Random _random = new(seed);

        public int Next(int min, int max) => _random.Next(min, max + 1);

        public bool Chance(double p) => _random.NextDouble() < p;

        public T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

        public void Shuffle<T>(IList<T> items)
        {
            for (var i = items.Count - 1; i > 0; i--)
            {
                var j = _random.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }

        /// <summary>A length around a median: half from min to the median, half above it, thinning toward max.</summary>
        public int Length(int min, int median, int max) =>
            _random.Next(2) == 0 ? _random.Next(min, median + 1) : median + (int)Math.Round((max - median) * Math.Pow(_random.NextDouble(), 3));

        /// <summary>Sentences of exactly <paramref name="length"/> characters, ending in a full stop.</summary>
        public string Text(int length)
        {
            var text = new StringBuilder();
            while (text.Length <= length)
            {
                var words = _random.Next(6, 15);
                for (var i = 0; i < words; i++)
                {
                    var word = Words[_random.Next(Words.Length)];
                    text.Append(i == 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word).Append(i == words - 1 ? ". " : " ");
                }
            }

            var cut = text.ToString(0, length).ToCharArray();
            if (length >= 2 && cut[^2] == ' ') cut[^2] = 's';
            cut[^1] = '.';
            return new string(cut);
        }

        /// <summary>A title of exactly <paramref name="length"/> characters: words, the first capitalized, no full stop.</summary>
        public string Title(int length)
        {
            var text = new StringBuilder();
            while (text.Length <= length)
            {
                var word = Words[_random.Next(Words.Length)];
                text.Append(text.Length == 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word).Append(' ');
            }

            var cut = text.ToString(0, length).ToCharArray();
            if (cut[^1] == ' ') cut[^1] = 's';
            return new string(cut);
        }

        /// <summary>About <paramref name="length"/> characters over <paramref name="lines"/> lines.</summary>
        public string Lines(int length, int lines)
        {
            if (lines <= 1 || length < lines * 12) return Text(length);
            var each = (length - (lines - 1)) / lines;
            return string.Join("\n", Enumerable.Range(0, lines).Select(_ => Text(each)));
        }

        /// <summary>The text as rich text runs, some words bold and some linked, spread through it.</summary>
        public List<JsonObject> Runs(string text, int bold, int links, bool italic, bool code)
        {
            var marks = bold + links + (italic ? 1 : 0) + (code ? 1 : 0);
            if (marks == 0) return [Run(text)];
            var words = text.Split(' ');
            var runs = new List<JsonObject>();
            var plain = new StringBuilder();
            var mark = 0;
            for (var i = 0; i < words.Length; i++)
            {
                var at = mark < marks ? (mark * 2 + 1) * words.Length / (marks * 2 + 1) : -1;
                if (i != at)
                {
                    plain.Append(words[i]);
                    if (i < words.Length - 1) plain.Append(' ');
                    continue;
                }

                var end = Math.Min(words.Length, i + 2);
                var phrase = string.Join(' ', words[i..end]);
                if (plain.Length > 0) runs.Add(Run(plain.ToString()));
                plain.Clear();
                runs.Add(mark < bold ? Run(phrase, bold: true)
                    : mark < bold + links ? Run(phrase, href: $"https://example.com/{words[i].Trim('.').ToLowerInvariant()}")
                    : italic && mark == bold + links ? Run(phrase, italic: true)
                    : Run(phrase, code: true));
                if (end < words.Length) plain.Append(' ');
                i = end - 1;
                mark++;
            }

            if (plain.Length > 0) runs.Add(Run(plain.ToString()));
            return runs;
        }
    }
}

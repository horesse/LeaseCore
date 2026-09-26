namespace LeaseCore.Documents;

/// <summary>DOC-2: what a tag puts into the document.</summary>
public enum TagKind
{
    /// <summary>Text: <c>{{contract.number}}</c>.</summary>
    String = 1,

    /// <summary>A QR code image in place of a paragraph that holds only the tag: <c>{{qr.contract}}</c>.</summary>
    Qr,

    /// <summary>A table: a row with the array's element tags (<c>{{item.cost}}</c>) repeats for every element.</summary>
    Array,
}

/// <summary>
/// DOC-2: one entry of the tag catalog. An array (<see cref="TagKind.Array"/>, e.g. <c>items</c>) names the prefix
/// of its element tags in <see cref="ElementPrefix"/> (<c>item</c>); an element tag (<c>item.chr.color</c>) names
/// its array in <see cref="Array"/>.
/// </summary>
/// <param name="Group">How the catalog groups tags for the reader: «Договор», «Клиент», «Предметы»…</param>
/// <param name="Sensitive">ORG-9: printed masked for a user without <c>pii.read</c>.</param>
public sealed record TagDefinition(
    string Code, string Name, TagKind Kind, string Group, string? Array = null, string? ElementPrefix = null, bool Sensitive = false);

/// <summary>DOC-3: a tag found in a template and where it stands.</summary>
/// <param name="Where">For the reader: «абзац 12», «таблица 2, строка 3», «колонтитул».</param>
/// <param name="Row">The table row it stands in (table and row numbers from 1), <c>null</c> outside a table.</param>
/// <param name="AloneInParagraph">The paragraph holds nothing but this tag (where a QR code may stand).</param>
public sealed record TagOccurrence(string Code, string Where, (int Table, int Row)? Row, bool AloneInParagraph);

/// <summary>DOC-3: what is wrong with a template; <see cref="Tag"/> is <c>null</c> for a syntax error.</summary>
/// <param name="Suggestion">The catalog tag the author probably meant.</param>
public sealed record TagProblem(string? Tag, string Message, string? Suggestion = null);

/// <summary>DOC-3: the tags of a template and its syntax errors, before they are checked against a catalog.</summary>
public sealed record TemplateScan(IReadOnlyList<TagOccurrence> Tags, IReadOnlyList<TagProblem> SyntaxProblems)
{
    public IReadOnlyList<string> Codes => Tags.Select(t => t.Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// DOC-3: checks the tags of a template against a catalog: every tag is known, element tags stand in a table row and
/// one row holds one array only, arrays are not used as text, and a QR tag is alone in its paragraph.
/// </summary>
public static class TagCheck
{
    public static IReadOnlyList<TagProblem> Check(TemplateScan scan, IReadOnlyCollection<TagDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(catalog);
        var byCode = catalog.ToDictionary(t => t.Code, StringComparer.Ordinal);
        var problems = new List<TagProblem>(scan.SyntaxProblems);

        foreach (var tag in scan.Tags)
        {
            if (!byCode.TryGetValue(tag.Code, out var definition))
            {
                problems.Add(new TagProblem(tag.Code, $"{{{{{tag.Code}}}}} нет в каталоге, {tag.Where}", Suggest(tag.Code, catalog)));
                continue;
            }

            switch (definition.Kind)
            {
                case TagKind.Array:
                    var element = catalog.FirstOrDefault(t => t.Array == definition.Code)?.Code ?? $"{definition.ElementPrefix}.*";
                    problems.Add(new TagProblem(
                        tag.Code, $"{{{{{tag.Code}}}}} — таблица, её не ставят в текст ({tag.Where}): поставьте в строку таблицы теги вроде {{{{{element}}}}}"));
                    break;
                case TagKind.Qr when !tag.AloneInParagraph:
                    problems.Add(new TagProblem(tag.Code, $"{{{{{tag.Code}}}}} — QR-код, в абзаце не должно быть ничего, кроме него ({tag.Where})"));
                    break;
                case TagKind.String when definition.Array is not null && tag.Row is null:
                    problems.Add(new TagProblem(
                        tag.Code, $"{{{{{tag.Code}}}}} — тег строки таблицы «{byCode.GetValueOrDefault(definition.Array)?.Name ?? definition.Array}», а стоит вне таблицы ({tag.Where})"));
                    break;
            }
        }

        foreach (var row in scan.Tags.Where(t => t.Row is not null).GroupBy(t => t.Row))
        {
            var arrays = row.Select(t => byCode.GetValueOrDefault(t.Code)?.Array).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            if (arrays.Count > 1)
            {
                problems.Add(new TagProblem(null, $"{row.First().Where}: в одной строке теги разных таблиц ({string.Join(", ", arrays)})"));
            }
        }

        return problems;
    }

    /// <summary>The closest catalog tag by edit distance, when it is close enough to be a typo.</summary>
    public static string? Suggest(string code, IEnumerable<TagDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(code);
        var best = catalog
            .Where(t => t.Kind != TagKind.Array)
            .Select(t => (t.Code, Distance: Distance(code, t.Code)))
            .OrderBy(x => x.Distance)
            .FirstOrDefault();
        return best.Code is not null && best.Distance <= Math.Max(2, code.Length / 4) ? best.Code : null;
    }

    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}

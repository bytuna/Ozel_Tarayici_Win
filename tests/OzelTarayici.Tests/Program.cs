using System.Globalization;
using OzelTarayici.Services;

int passed = 0;
int failed = 0;

void Assert(bool condition, string name, string? detail = null)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.Error.WriteLine($"[FAIL] {name}" + (detail is null ? "" : $" -> {detail}"));
    }
}

void AssertSingleSecret(string line, string expectedSecret, string expectedPrefix, string testName)
{
    var spans = StickyNoteSecretParser.FindSecretSpans(line);
    if (spans.Count != 1)
    {
        Assert(false, testName, $"Expected 1 span, got {spans.Count}");
        return;
    }

    var span = spans[0];
    var actualPrefix = line[..span.Start];
    var ok = span.SecretValue == expectedSecret &&
             actualPrefix == expectedPrefix &&
             span.Start + span.Length <= line.Length;
    Assert(ok, testName, $"prefix='{actualPrefix}', secret='{span.SecretValue}'");
}

// 1. Keyword detection (TR & EN, : and =)
AssertSingleSecret("Password : abc123", "abc123", "Password : ", "English Password with spaces around colon");
AssertSingleSecret("şifre : 1234", "1234", "şifre : ", "Turkish sifre lowercase");
AssertSingleSecret("ŞİFRE=xyz!9", "xyz!9", "ŞİFRE=", "Turkish uppercase SIFRE with equals");
AssertSingleSecret("Parola: p@ss w0rd", "p@ss w0rd", "Parola: ", "Turkish Parola with inner space");
AssertSingleSecret("API Key: sk-test-123", "sk-test-123", "API Key: ", "API Key keyword");
AssertSingleSecret("Wifi şifrem: ev1234   ", "ev1234", "Wifi şifrem: ", "Trailing spaces trimmed from secret");

// 2. Turkish casing under invariant/en-US culture
var prevCulture = CultureInfo.CurrentCulture;
try
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    AssertSingleSecret("ŞİFREM : gizli42", "gizli42", "ŞİFREM : ", "Turkish uppercase I-dot under en-US culture");
}
finally
{
    CultureInfo.CurrentCulture = prevCulture;
}

// 3. Inline ||secret|| syntax
{
    var line = "Token ||abc|| ve ||def|| burada";
    var spans = StickyNoteSecretParser.FindSecretSpans(line);
    var ok = spans.Count == 2 &&
             spans[0].SecretValue == "abc" &&
             line.Substring(spans[0].Start, spans[0].Length) == "||abc||" &&
             spans[1].SecretValue == "def" &&
             line.Substring(spans[1].Start, spans[1].Length) == "||def||";
    Assert(ok, "Multiple inline ||secret|| spans");
}

// 4. Keyword wrapped in ||...||
AssertSingleSecret("Şifre: ||gizli99||", "gizli99", "Şifre: ", "Keyword value wrapped in ||...||");

// 5. Inline code & protectedRanges protection
{
    var spans = StickyNoteSecretParser.FindSecretSpans("Kod: `a || b || c` kontrol");
    Assert(spans.Count == 0, "Logical OR inside inline backticks is not treated as secret", $"count={spans.Count}");
}
{
    var line = "Şifre: `abc123`";
    AssertSingleSecret(line, "`abc123`", "Şifre: ", "Keyword value still detected even if wrapped in backticks");
}
{
    var line = "a ||secret|| b";
    var spans = StickyNoteSecretParser.FindSecretSpans(line, [(2, 10)]);
    Assert(spans.Count == 0, "Protected range suppresses ||secret||", $"count={spans.Count}");
}

// 6. False positives & empty guards
Assert(StickyNoteSecretParser.FindSecretSpans("pasaport: 12345").Count == 0, "Partial word 'pasaport' ignored");
Assert(StickyNoteSecretParser.FindSecretSpans("spin: 45").Count == 0, "Partial word 'spin' ignored");
Assert(StickyNoteSecretParser.FindSecretSpans("Şifre:   ").Count == 0, "Empty value after keyword ignored");
Assert(StickyNoteSecretParser.FindSecretSpans("https://example.com/login").Count == 0, "URL without password keyword ignored");

// 7. StripSecretsForSearch redaction
{
    var note = "Wifi Bilgileri\nŞifre: gizli123\n```\npassword: rawcode\n```";
    var stripped = StickyNoteSecretParser.StripSecretsForSearch(note);
    var ok = stripped.Contains("Wifi Bilgileri", StringComparison.Ordinal) &&
             stripped.Contains("Şifre:", StringComparison.Ordinal) &&
             !stripped.Contains("gizli123", StringComparison.Ordinal) &&
             stripped.Contains("rawcode", StringComparison.Ordinal);
    Assert(ok, "StripSecretsForSearch hides secrets while keeping title, label, and fenced code", stripped);
}

// 8. Checklist-stripped line & URL adjacency
AssertSingleSecret("Wifi Şifre: Abc!99", "Abc!99", "Wifi Şifre: ", "Checklist-stripped line preserves label and detects secret");
{
    var line = "https://site.com ||tok123|| giris";
    var spans = StickyNoteSecretParser.FindSecretSpans(line);
    var ok = spans.Count == 1 &&
             spans[0].SecretValue == "tok123" &&
             line[..spans[0].Start] == "https://site.com ";
    Assert(ok, "URL remains intact when followed by ||secret||");
}

Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

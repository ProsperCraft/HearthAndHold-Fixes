using Newtonsoft.Json;
using ProsperCraft.HHHelpFix;
using Vintagestory.API.Common;
using Vintagestory.Common;

int failures = 0, checks = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL: " + what); } }

static List<string> Parse(string vtml) { var log = new ErrorLog(); VtmlParser.Tokenize(log, vtml); return log.Errors; }

// 1. Unit cases.
Check(VtmlEscape.Escape("/hh order <player> follow") == "/hh order &lt;player&gt; follow", "plain placeholder escaped");
Check(VtmlEscape.Escape("<font color=\"orange\">Hi</font>") == "<font color=\"orange\">Hi</font>", "font kept");
Check(VtmlEscape.Escape("a <strong>b</strong> <br/> c") == "a <strong>b</strong> <br/> c", "strong/br kept");
Check(VtmlEscape.Escape("<a href=\"command:///hh villages\">list</a>") == "<a href=\"command:///hh villages\">list</a>", "link kept");
Check(VtmlEscape.Escape("x -> y") == "x -&gt; y", "lone > escaped");
Check(VtmlEscape.Escape("1 < 2") == "1 &lt; 2", "lone < escaped");
Check(VtmlEscape.Escape("<i>[town]</i> <town>") == "<i>[town]</i> &lt;town&gt;", "mixed");
Check(VtmlEscape.Escape("&lt;x&gt;") == "&lt;x&gt;", "already escaped untouched");
Check(VtmlEscape.Escape(null) == "", "null");
Check(VtmlEscape.Escape("<<player>") == "&lt;&lt;player&gt;", "double <");
Check(VtmlEscape.Escape("<bold>") == "&lt;bold&gt;", "unknown tag name starting with b");

// 2. English command translations from the installed mod, wrapped like the vanilla /help line.
var lang = Path.Combine(Environment.GetEnvironmentVariable("HH_DIR")!, "assets", "hearthandhold", "lang", "en.json");
var strings = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(lang))!
    .Where(entry => entry.Key.StartsWith("cmd-", StringComparison.Ordinal))
    .Select(entry => entry.Value).ToList();
int brokenBefore = 0;
foreach (var s in strings)
{
    string line(string d) => "<code>/hh x <i>&lt;arg&gt;</i> </code> :  " + d + "\n";
    if (Parse(line(s)).Count > 0) brokenBefore++;
    var errs = Parse(line(VtmlEscape.Escape(s)));
    Check(errs.Count == 0, "escaped still breaks: " + s + " => " + string.Join("; ", errs));
}
Check(brokenBefore > 0, "reproduced the original breakage");
// Whole help page in one message, as the client renders it.
string page = string.Concat(strings.Select(s => "<code>/hh x</code> :  " + VtmlEscape.Escape(s) + "\n"));
Check(Parse(page).Count == 0, "whole escaped help page parses");
Check(Parse(string.Concat(strings.Select(s => "<code>/hh x</code> :  " + s + "\n"))).Count > 0, "whole original page fails like in the client log");

// 3. The real game command class: descriptions rewritten and replies escaped through the wrapper.
Check(HHHelpFixSystem.HandlerField(typeof(ChatCommandImpl)) != null, "ChatCommandImpl.handler field found");
var cmd = new ChatCommandImpl(null!, "order", null);
cmd.WithDescription("Give an order (dev): /hh order <player> follow|hold");
cmd.WithExamples("/hh order <player> hold");
cmd.HandleWith(_ => TextCommandResult.Success("Use /hh order <player> <mode>"));
Check(HHHelpFixSystem.FixTexts(cmd) == 2, "two texts changed");
Check(cmd.Description == "Give an order (dev): /hh order &lt;player&gt; follow|hold", "description escaped: " + cmd.Description);
Check(cmd.Examples[0] == "/hh order &lt;player&gt; hold", "example escaped");
Check(HHHelpFixSystem.WrapHandler(cmd), "handler wrapped");
var handler = (OnCommandDelegate)HHHelpFixSystem.HandlerField(typeof(ChatCommandImpl))!.GetValue(cmd)!;
var res = handler(null!);
Check(res.StatusMessage == "Use /hh order &lt;player&gt; &lt;mode&gt;", "reply escaped: " + res.StatusMessage);
Check(Parse(res.StatusMessage).Count == 0, "reply parses");

Console.WriteLine($"{checks - failures}/{checks} checks passed; {brokenBefore}/{strings.Count} real strings broke chat before the fix.");
return failures == 0 ? 0 : 1;

// Captures VTML parser errors exactly as the client chat window would log them.
sealed class ErrorLog : LoggerBase
{
    public readonly List<string> Errors = [];
    protected override void LogImpl(EnumLogType logType, string format, params object[] args)
    {
        if (logType is EnumLogType.Error or EnumLogType.Fatal) Errors.Add(args.Length > 0 ? string.Format(format, args) : format);
    }
}


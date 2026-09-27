using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace LeaseCore.Api.IntegrationTests.E2E.Demo;

/// <summary>
/// Records the demo video (вне ТЗ): each user is a take of its own browser context with video on; the page gets a
/// visible cursor, a ripple on every click, a frame around what the narration points at and a chapter chip. The
/// narration goes to subtitles. <see cref="CutAsync"/> glues the takes with ffmpeg into <c>leasecore-demo.mp4</c>
/// (subtitles burnt in), <c>leasecore-demo-clean.mp4</c> (no subtitles) and <c>leasecore-demo.srt</c>.
/// </summary>
internal sealed partial class DemoFilm(ApiFixture api, Browser browser, string folder)
{
    private const int Width = 1440;
    private const int Height = 900;

    private readonly List<Take> _takes = [];

    /// <summary>A new take signed in as <paramref name="userName"/>; with <paramref name="showLogin"/> the login form is typed on camera.</summary>
    /// <param name="opening">The first subtitle, shown from the first frame of the take.</param>
    public async Task<Take> TakeAsync(string userName, bool showLogin = false, string? opening = null)
    {
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = api.WebAddress,
            Locale = "ru-RU",
            ViewportSize = new ViewportSize { Width = Width, Height = Height },
            RecordVideoDir = Path.Combine(folder, "takes"),
            RecordVideoSize = new RecordVideoSize { Width = Width, Height = Height },
        });
        context.SetDefaultTimeout(20_000);
        await context.AddInitScriptAsync(Overlay.Script);
        var page = await context.NewPageAsync();
        var take = new Take(page, Stopwatch.StartNew());
        _takes.Add(take);
        if (opening is not null)
        {
            await take.SayAsync(opening);
        }

        await page.GotoAsync("/");
        await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal));
        if (showLogin)
        {
            await page.WaitForTimeoutAsync(1200);
            await take.TypeAsync(page.Locator("#username"), userName);
            await take.TypeAsync(page.Locator("#password"), ApiFixture.DevPassword);
            await take.ClickAsync(page.Locator("#kc-login"));
        }
        else
        {
            await page.Locator("#username").FillAsync(userName);
            await page.Locator("#password").FillAsync(ApiFixture.DevPassword);
            await page.Keyboard.PressAsync("Enter");
        }

        await page.WaitForURLAsync(url => url.StartsWith(api.WebAddress, StringComparison.Ordinal) && !url.Contains("code=", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        if (!showLogin)
        {
            // The quick login stays out of the film.
            take.CutBefore();
        }

        return take;
    }

    /// <summary>Closes the takes and glues them into the video and the subtitles.</summary>
    public async Task CutAsync()
    {
        foreach (var take in _takes)
        {
            await take.EndAsync();
        }

        var parts = new List<string>();
        var subtitles = new List<(TimeSpan From, TimeSpan To, string Text)>();
        var offset = TimeSpan.Zero;
        for (var i = 0; i < _takes.Count; i++)
        {
            var take = _takes[i];
            var part = Path.Combine(folder, "takes", $"part-{i}.mp4");
            // Re-encoded one by one at a constant rate, so the concat below does not drift.
            await FfmpegAsync($"-y -ss {Seconds(take.Start)} -i \"{await take.Page.Video!.PathAsync()}\" -t {Seconds(take.End - take.Start)} " +
                $"-vf \"fps=30,format=yuv420p\" -c:v libx264 -preset slow -crf 18 -an \"{part}\"");
            var length = await DurationAsync(part);
            subtitles.AddRange(take.Captions.Select(c => (offset + c.From - take.Start, offset + c.To - take.Start, c.Text)));
            parts.Add(part);
            offset += length;
        }

        var list = Path.Combine(folder, "takes", "parts.txt");
        await File.WriteAllLinesAsync(list, parts.Select(p => $"file '{p}'"));
        var clean = Path.Combine(folder, "leasecore-demo-clean.mp4");
        await FfmpegAsync($"-y -f concat -safe 0 -i \"{list}\" -c copy -movflags +faststart \"{clean}\"");

        await File.WriteAllTextAsync(Path.Combine(folder, "leasecore-demo.srt"), Srt(subtitles), new UTF8Encoding(false));
        var ass = Path.Combine(folder, "takes", "subtitles.ass");
        await File.WriteAllTextAsync(ass, Ass(subtitles), new UTF8Encoding(false));
        await FfmpegAsync($"-y -i \"{clean}\" -vf \"ass='{ass}'\" -c:v libx264 -preset slow -crf 18 -movflags +faststart \"{Path.Combine(folder, "leasecore-demo.mp4")}\"");
    }

    private static string Srt(IEnumerable<(TimeSpan From, TimeSpan To, string Text)> subtitles)
    {
        var text = new StringBuilder();
        var n = 1;
        foreach (var (from, to, line) in subtitles)
        {
            text.Append(CultureInfo.InvariantCulture, $"{n++}\n{Stamp(from)} --> {Stamp(to)}\n{line}\n\n");
        }

        return text.ToString();

        static string Stamp(TimeSpan t) => t.ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The same subtitles for burning in, laid out in the video's own pixels (an SRT is scaled from 384×288 and comes out
    /// huge): white text on a translucent dark box at the bottom, at most two lines over the content column.
    /// </summary>
    private static string Ass(IEnumerable<(TimeSpan From, TimeSpan To, string Text)> subtitles)
    {
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: {Width}
            PlayResY: {Height}
            WrapStyle: 0
            ScaledBorderAndShadow: yes

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,DejaVu Sans,25,&H00FFFFFF,&H00FFFFFF,&H30181818,&H30181818,0,0,0,0,100,100,0,0,3,10,0,2,300,60,44,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

            """));
        foreach (var (from, to, line) in subtitles)
        {
            text.Append(CultureInfo.InvariantCulture, $"Dialogue: 0,{Stamp(from)},{Stamp(to)},Default,,0,0,0,,{line}\n");
        }

        return text.ToString();

        static string Stamp(TimeSpan t) => t.ToString(@"h\:mm\:ss\.ff", CultureInfo.InvariantCulture);
    }

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);

    private static async Task<TimeSpan> DurationAsync(string file)
    {
        var output = await RunAsync("ffprobe", $"-v error -show_entries format=duration -of csv=p=0 \"{file}\"");
        return TimeSpan.FromSeconds(double.Parse(output.Trim(), CultureInfo.InvariantCulture));
    }

    private static Task FfmpegAsync(string arguments) => RunAsync("ffmpeg", "-hide_banner -loglevel error " + arguments);

    private static async Task<string> RunAsync(string tool, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(tool, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })
            ?? throw new InvalidOperationException($"{tool} did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? await output : throw new InvalidOperationException($"{tool} {arguments}: {await error}");
    }

    /// <summary>One user's browser on camera: moves the cursor like a person, and keeps the narration's timing.</summary>
    internal sealed partial class Take(IPage page, Stopwatch clock)
    {
        private (float X, float Y) _mouse = (Width / 2f, Height / 2f);
        private (TimeSpan From, string Text)? _caption;
        private TimeSpan _readUntil;

        public IPage Page => page;

        public List<(TimeSpan From, TimeSpan To, string Text)> Captions { get; } = [];

        public TimeSpan Start { get; private set; }

        public TimeSpan End { get; private set; }

        public void CutBefore() => Start = clock.Elapsed;

        /// <summary>
        /// Shows the next subtitle once the previous one has been on screen long enough to read, and keeps it until the
        /// next one. Reading speed: about 15 characters a second, never under 2,5 s.
        /// </summary>
        public async Task SayAsync(string text)
        {
            await ReadAsync();
            Close();
            // Numbers stay whole on a wrap: «32 000 EUR», «25 %».
            text = Glue().Replace(text, "$1\u00A0");
            _caption = (clock.Elapsed, text);
            _readUntil = clock.Elapsed + TimeSpan.FromSeconds(Math.Max(2.5, text.Length / 15.0));
        }

        /// <summary>Holds the picture until the current subtitle has been read.</summary>
        public async Task ReadAsync()
        {
            var left = _readUntil - clock.Elapsed;
            if (left > TimeSpan.Zero)
            {
                await page.WaitForTimeoutAsync((float)left.TotalMilliseconds);
            }
        }

        /// <summary>The chip in the corner: which part of the path the film is on.</summary>
        public Task ChapterAsync(string chapter) => page.EvaluateAsync("c => window.__demo.chapter(c)", chapter);

        public Task PauseAsync(int ms = 800) => page.WaitForTimeoutAsync(ms);

        /// <summary>
        /// The cursor glides to the element, then Playwright clicks it: if the layout moved meanwhile, the click still lands
        /// on the element, not on the spot where it was.
        /// </summary>
        public async Task ClickAsync(ILocator target)
        {
            await PointAsync(target);
            await target.ClickAsync();
            await page.WaitForTimeoutAsync(700);
        }

        /// <summary>Moves the cursor onto the element and lets it rest there.</summary>
        public async Task PointAsync(ILocator target)
        {
            await target.ScrollIntoViewIfNeededAsync();
            var box = await target.BoundingBoxAsync() ?? throw new InvalidOperationException($"{target} is not on the page.");
            var to = (X: box.X + box.Width / 2, Y: box.Y + box.Height / 2);
            var distance = MathF.Sqrt(MathF.Pow(to.X - _mouse.X, 2) + MathF.Pow(to.Y - _mouse.Y, 2));
            await page.Mouse.MoveAsync(to.X, to.Y, new() { Steps = Math.Clamp((int)(distance / 18), 8, 40) });
            _mouse = to;
            await page.WaitForTimeoutAsync(250);
        }

        /// <summary>Types like a person: the field is cleared first.</summary>
        public async Task TypeAsync(ILocator field, string text, bool commit = false)
        {
            await ClickAsync(field);
            await field.PressAsync("Control+A");
            await field.PressAsync("Backspace");
            await field.PressSequentiallyAsync(text, new() { Delay = 70 });
            if (commit)
            {
                await field.PressAsync("Tab");
            }

            await page.WaitForTimeoutAsync(400);
        }

        /// <summary>A native select does not render its list in a headless video: the cursor clicks it and the value changes.</summary>
        public async Task SelectAsync(ILocator select, SelectOptionValue option)
        {
            await PointAsync(select);
            await page.EvaluateAsync("([x, y]) => window.__demo.ripple(x, y)", new[] { _mouse.X, _mouse.Y });
            await select.SelectOptionAsync(option);
            await page.WaitForTimeoutAsync(600);
        }

        /// <summary>Frames the element the narration talks about.</summary>
        public async Task HighlightAsync(ILocator target, int ms = 2600)
        {
            await target.ScrollIntoViewIfNeededAsync();
            await target.EvaluateAsync("(el, ms) => window.__demo.frame(el, ms)", ms);
        }

        public async Task ScrollAsync(int dy)
        {
            await page.Mouse.WheelAsync(0, dy);
            await page.WaitForTimeoutAsync(700);
        }

        public async Task EndAsync()
        {
            if (End != TimeSpan.Zero)
            {
                return;
            }

            await ReadAsync();
            await page.WaitForTimeoutAsync(600);
            Close();
            End = clock.Elapsed;
            await page.Context.CloseAsync();
        }

        [GeneratedRegex(@"(\d) (?=\d{3}\b|%|EUR|BYN|мес)")]
        private static partial Regex Glue();

        private void Close()
        {
            if (_caption is { } c)
            {
                Captions.Add((c.From, clock.Elapsed, c.Text));
                _caption = null;
            }
        }
    }

    /// <summary>Injected into every page of a take, the Keycloak login included.</summary>
    private static class Overlay
    {
        public const string Script = """
            (() => {
              if (window.__demo) return;
              const layer = () => {
                let l = document.getElementById('__demo');
                if (!l && document.body) {
                  l = document.createElement('div');
                  l.id = '__demo';
                  l.style.cssText = 'position:fixed;inset:0;pointer-events:none;z-index:2147483647';
                  document.body.appendChild(l);
                  const s = document.createElement('style');
                  s.textContent = `
                    #__demo-cursor{position:fixed;width:22px;height:22px;margin:-3px 0 0 -4px;transition:transform .12s}
                    #__demo-cursor.down{transform:scale(.82)}
                    .__demo-ripple{position:fixed;width:44px;height:44px;margin:-22px 0 0 -22px;border-radius:50%;
                      background:rgba(99,102,241,.35);border:2px solid rgba(79,70,229,.9);animation:__demo-r .6s ease-out forwards}
                    @keyframes __demo-r{from{transform:scale(.3);opacity:1}to{transform:scale(1.6);opacity:0}}
                    .__demo-frame{position:fixed;border:3px solid #f59e0b;border-radius:10px;box-shadow:0 0 0 9999px rgba(15,23,42,.18);
                      animation:__demo-f .35s ease-out}
                    @keyframes __demo-f{from{opacity:0;transform:scale(1.04)}to{opacity:1;transform:none}}
                    #__demo-chapter{position:fixed;top:14px;right:18px;padding:6px 12px;border-radius:999px;background:rgba(24,24,27,.86);
                      color:#fff;font:500 13px/1.2 Geist,Inter,system-ui,sans-serif;letter-spacing:.01em}`;
                  l.appendChild(s);
                  const c = document.createElement('div');
                  c.id = '__demo-cursor';
                  c.innerHTML = '<svg width="22" height="22" viewBox="0 0 24 24"><path d="M4 2l15 9-6.5 1.6L9.6 19z" fill="#111" stroke="#fff" stroke-width="1.6" stroke-linejoin="round"/></svg>';
                  const p = JSON.parse(sessionStorage.getItem('__demo-mouse') || '[720,450]');
                  c.style.left = p[0] + 'px'; c.style.top = p[1] + 'px';
                  l.appendChild(c);
                  const chapter = sessionStorage.getItem('__demo-chapter');
                  if (chapter) window.__demo.chapter(chapter);
                }
                return l;
              };
              window.__demo = {
                chapter(text) {
                  sessionStorage.setItem('__demo-chapter', text);
                  const l = layer(); if (!l) return;
                  let chip = document.getElementById('__demo-chapter');
                  if (!chip) { chip = document.createElement('div'); chip.id = '__demo-chapter'; l.appendChild(chip); }
                  chip.textContent = text;
                },
                ripple(x, y) {
                  const l = layer(); if (!l) return;
                  const r = document.createElement('div'); r.className = '__demo-ripple';
                  r.style.left = x + 'px'; r.style.top = y + 'px';
                  l.appendChild(r); setTimeout(() => r.remove(), 700);
                },
                frame(el, ms) {
                  const l = layer(); if (!l) return;
                  const b = el.getBoundingClientRect(); const f = document.createElement('div'); f.className = '__demo-frame';
                  f.style.left = (b.left - 6) + 'px'; f.style.top = (b.top - 6) + 'px';
                  f.style.width = (b.width + 12) + 'px'; f.style.height = (b.height + 12) + 'px';
                  l.appendChild(f); setTimeout(() => f.remove(), ms);
                },
              };
              document.addEventListener('mousemove', e => {
                const l = layer(); if (!l) return;
                const c = document.getElementById('__demo-cursor');
                c.style.left = e.clientX + 'px'; c.style.top = e.clientY + 'px';
                sessionStorage.setItem('__demo-mouse', JSON.stringify([e.clientX, e.clientY]));
              }, true);
              document.addEventListener('mousedown', e => {
                window.__demo.ripple(e.clientX, e.clientY);
                document.getElementById('__demo-cursor')?.classList.add('down');
              }, true);
              document.addEventListener('mouseup', () => document.getElementById('__demo-cursor')?.classList.remove('down'), true);
              document.addEventListener('DOMContentLoaded', layer);
            })();
            """;
    }
}

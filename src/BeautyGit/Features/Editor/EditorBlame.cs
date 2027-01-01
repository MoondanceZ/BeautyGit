using AwA.Arc;
using AwA.Arc.Editor;

namespace BeautyGit;

public sealed partial class MainPage
{
    // Cache one small range per revision, but render only the active line.
    sealed class EditorBlame : ICodeEditorInlayHintsProvider, IDisposable
    {
        readonly Repository source;
        readonly LocalEditor file;
        readonly IDisposable registration;
        CancellationTokenSource? pending;
        readonly Func<string?> head;
        (int Line, int Version, string? Head) requested;
        Dictionary<int, BlameLine> nearby = [];
        int first,
            last;
        public CodeEditorInlayHint? Hint { get; private set; }
        public event Action? Changed;

        public EditorBlame(Repository source, LocalEditor file, Func<string?> head)
        {
            this.source = source;
            this.file = file;
            this.head = head;
            registration = file.Buffer!.RegisterInlayHintsProvider(this);
        }

        public void Dispose()
        {
            pending?.Cancel();
            registration.Dispose();
        }

        public async void Move(int line)
        {
            if (file.Buffer is not { } doc || line < 1 || line > doc.LineCount)
                return;
            var current = head();
            if (requested == (line, doc.Version, current))
                return;
            var valid = requested.Version == doc.Version && requested.Head == current;
            if (!valid)
                nearby.Clear();
            requested = (line, doc.Version, current);
            if (valid && nearby.TryGetValue(line, out var cached) && doc.GetLineLength(line) > 0)
            {
                pending?.Cancel();
                Display(doc, cached);
                return;
            }
            if (Hint != null)
            {
                Hint = null;
                Changed?.Invoke();
            }
            if (valid && pending is { IsCancellationRequested: false } && line >= first && line <= last)
                return;
            pending?.Cancel();
            if (doc.GetLineLength(line) == 0)
                return;
            first = Math.Max(1, line - 12);
            last = Math.Min(doc.LineCount, line + 12);
            using var wait = new CancellationTokenSource();
            pending = wait;
            try
            {
                await Task.Delay(file.Dirty ? 200 : 65, wait.Token);
                if (doc.IsDisposed || requested.Version != doc.Version)
                    return;
                var rows = await source.BlameEditorLines(file.Path, first, last, file.Dirty ? file.Document!.BlameInput(file.Text) : null, wait.Token);
                if (wait.IsCancellationRequested || doc.IsDisposed || requested.Version != doc.Version || head() != current)
                    return;
                nearby = rows;
                if (rows.TryGetValue(requested.Line, out var row) && doc.GetLineLength(row.Number) > 0)
                    Display(doc, row);
            }
            catch (Exception ex)
                when (ex
                        is OperationCanceledException
                            or IOException
                            or InvalidOperationException
                            or ArgumentException
                            or UnauthorizedAccessException
                            or System.ComponentModel.Win32Exception
                )
            {
                // Branch switches, deleted files and unavailable history must not interrupt edits.
            }
            finally
            {
                if (pending == wait)
                    pending = null;
            }
        }

        void Display(EditorDocument doc, BlameLine row)
        {
            var local = row.Id.All(c => c == '0');
            var stamp = row.When is { } when ? Since(when.LocalDateTime) : row.Date;
            var label = local ? Strings.Uncommitted : $"{row.Author}，{stamp}  ·  {row.Summary}";
            Hint = new(new(row.Number, doc.GetLineMaxColumn(row.Number)), "   " + Shorten(label, 78), PaddingLeft: true, Tooltip: local ? label : BlameTooltip(row));
            Changed?.Invoke();
        }

        public ValueTask<IReadOnlyList<CodeEditorInlayHint>?> ProvideInlayHintsAsync(EditorDocument document, AwA.Arc.Editor.TextRange range, CancellationToken cancellationToken)
        {
            var hint = Hint;
            return ValueTask.FromResult<IReadOnlyList<CodeEditorInlayHint>?>(
                !cancellationToken.IsCancellationRequested && hint != null && hint.Position.LineNumber >= range.StartLineNumber && hint.Position.LineNumber <= range.EndLineNumber
                    ? [hint]
                    : null
            );
        }
    }
}

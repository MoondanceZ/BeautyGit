using AwA.Arc;
using AwA.Arc.Editor;

namespace BeautyGit;

public sealed partial class MainPage
{
    // Retain just the active line. Inlay hints are never part of the saved text.
    sealed class EditorBlame : ICodeEditorInlayHintsProvider, IDisposable
    {
        readonly Repository source;
        readonly LocalEditor file;
        readonly IDisposable registration;
        CancellationTokenSource? pending;
        (int Line, int Version) requested;
        public CodeEditorInlayHint? Hint { get; private set; }
        public event Action? Changed;

        public EditorBlame(Repository source, LocalEditor file)
        {
            this.source = source;
            this.file = file;
            registration = file.Buffer!.RegisterInlayHintsProvider(this);
        }

        public void Dispose()
        {
            pending?.Cancel();
            registration.Dispose();
        }

        public async void Move(int line)
        {
            if (file.Buffer is not { } doc || requested == (line, doc.Version))
                return;
            requested = (line, doc.Version);
            pending?.Cancel();
            if (Hint != null)
            {
                Hint = null;
                Changed?.Invoke();
            }
            using var wait = new CancellationTokenSource();
            pending = wait;
            try
            {
                await Task.Delay(350, wait.Token);
                if (doc.IsDisposed || line > doc.LineCount || doc.GetLineLength(line) == 0)
                    return;
                var row = await source.BlameEditorLine(file.Path, line, file.Dirty ? file.Document!.BlameInput(file.Text) : null, wait.Token);
                if (wait.IsCancellationRequested || doc.IsDisposed || row == null)
                    return;
                var local = row.Id.All(c => c == '0');
                var stamp = row.When is { } when ? Since(when.LocalDateTime) : row.Date;
                var label = local ? "尚未提交" : $"{row.Author}，{stamp}  ·  {row.Summary}";
                Hint = new(new(line, doc.GetLineMaxColumn(line)), "   " + Shorten(label, 78), PaddingLeft: true, Tooltip: local ? label : BlameTooltip(row));
                Changed?.Invoke();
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

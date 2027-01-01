namespace BeautyGit;

public sealed partial class MainPage
{
    static string PreferencesTitle => Strings.Preferences;
    Func<Action?, bool>? preferencesGuard;
    Func<Node>? preferencesPrompt;
    Action? showUpdates;

    bool ProtectPreferences(Action? resume = null) => InPreferences && preferencesGuard?.Invoke(resume) == true;

    void StayInPreferences() => Update(() => preferencesPrompt = null);

    Node ConfirmPreferencesExit(Action discard, Action save)
    {
        var question = Strings.SaveSettingsChanges;
        var panel = Box(
            "modal",
            Box("line modalHeader", T(question, "headline grow wrap"), Tool(L.X, Strings.KeepEditing, StayInPreferences, "modalClose")),
            Box("modalBody", T(Strings.DiscardingLosesUnsavedChangesInAllSections, "wrap")),
            Box(
                "line modalFooter",
                Btn(Strings.DiscardChanges, discard, null, "flat error discardPrefs"),
                Gap(),
                Btn(Strings.KeepEditing, StayInPreferences, null, "outline cancelDialog"),
                Btn(Strings.SaveAndExit, save, L.Check, "primary saveAndExitPrefs")
            )
        );
        panel.Ref = dialogFrame;
        panel.Role = Role.AlertDialog;
        panel.AriaLabel = question;
        panel.TabIndex = -1;
        return DialogScope(panel);
    }

    void Settings()
    {
        if (!InPreferences)
            PreferencesPage(0);
    }

    void PreferencesPage(int section)
    {
        if (LeaveDocument(() => PreferencesPage(section)))
            return;
        var focusTemplates = section == 3;
        if (section == 5)
            section = 0;
        if (section == 3)
            section = 2;
        static string[] SectionLabels() =>
            [Strings.Appearance, Strings.GitSettings, Strings.AICommit, Strings.Templates, Strings.GitSync, Strings.AuthorAvatars, Strings.Shortcuts, Strings.About];
        SvgDocument[] icons = [L.Palette, Graphic("branch"), L.Sparkles, L.SquarePen, L.RefreshCw, L.User, ShortcutIcon, L.Info];
        var aiCommitScroll = new Ref<Element>();
        var showDeviconNotice = false;
        var form = prefs.SettingsDraft();
        var git = new GitDraft(form, home ? null : data, home ? null : repo);
        var syncRoot = git.Source?.Root;
        var interval = form.Sync.FetchMinutes.ToString();
        var cacheDays = form.AvatarCacheDays.ToString();
        void ClearAvatars() => Run(Strings.ClearingAvatarCache, async () =>
            {
                ResetPhotos();
                await Task.Run(avatarCache.Clear, lifetime.Token);
                Notify(ToastKind.Success, Strings.AvatarCacheCleared);
            });
        var draft = new TemplateDraft(form);
        (string[] Paths, string[] Models) SavedServices() => ([prefs.ApiBase, prefs.Codex, prefs.Agy], [prefs.Model, prefs.CodexModel, prefs.AgyModel]);
        var savedServices = SavedServices();
        string[] paths = [.. savedServices.Paths],
            models = [.. savedServices.Models];
        var key = apiKey;
        string[] availableModels = [];
        var filterModels = false;
        int start = -1,
            end = -1,
            editVersion = 0;
        string? promptPreview = null;
        var example = false;
        void Change(Action change) =>
            Update(() =>
            {
                change();
                error = null;
            });
        void Edit(Action change) =>
            Change(() =>
            {
                change();
                promptPreview = null;
                dropdown = Dropdown.None;
                filterModels = false;
                start = end = -1;
                editVersion++;
            });
        bool ServiceChanged(int id) => paths[id] != savedServices.Paths[id] || models[id] != savedServices.Models[id];
        bool ServicesChanged() =>
            form.Provider != prefs.Provider
            || form.FollowUiLanguage != prefs.FollowUiLanguage
            || form.Language != prefs.Language
            || key != apiKey
            || ServiceChanged(0)
            || ServiceChanged(1)
            || ServiceChanged(2);
        bool TemplatesChanged() => draft.Default != prefs.Template || !draft.Items.SequenceEqual(prefs.Templates);
        bool Changed(int id) =>
            id switch
            {
                0 => form.UiLanguage != prefs.UiLanguage
                    || form.Theme != prefs.Theme
                    || form.Accent != prefs.Accent
                    || form.EditorSave != prefs.EditorSave
                    || form.Fonts != prefs.Fonts
                    || form.ShowReviewMarks != prefs.ShowReviewMarks
                    || form.CommitTimeFormat != prefs.CommitTimeFormat
                    || form.Avatars != prefs.Avatars
                    || form.DetailAvatars != prefs.DetailAvatars
                    || form.AvatarSource != prefs.AvatarSource
                    || form.AvatarStyle != prefs.AvatarStyle
                    || form.AvatarUrls != prefs.AvatarUrls
                    || cacheDays != prefs.AvatarCacheDays.ToString(),
                1 => form.GitPath != prefs.GitPath
                    || form.WorktreeDirectory != prefs.WorktreeDirectory
                    || form.IgnoreCrAtEol != prefs.IgnoreCrAtEol
                    || form.ExplorerMenu.Normalize() != prefs.ExplorerMenu.Normalize()
                    || git.ConfigChanged,
                2 => ServicesChanged() || TemplatesChanged(),
                4 => form.Sync != prefs.Sync || form.RepositoryPull(syncRoot) != prefs.RepositoryPull(syncRoot) || interval != prefs.Sync.FetchMinutes.ToString(),
                6 => !form.Shortcuts.OrderBy(v => v.Key).SequenceEqual(prefs.Shortcuts.OrderBy(v => v.Key)),
                7 => form.AutoCheckUpdates != prefs.AutoCheckUpdates,
                _ => false,
            };
        bool HasChanges() => Enumerable.Range(0, icons.Length).Any(Changed);
        void RevealTemplate() =>
            Root?.RequestAfterLayout(() =>
            {
                var scroller = aiCommitScroll.Current?.ScrollController ?? aiCommitScroll.Current?.GetScrollContainer();
                if (scroller != null && scroller.MaxOffset.Y > 0)
                    scroller.JumpTo(0, scroller.MaxOffset.Y);
            });
        void Insert(string variable)
        {
            var text = draft.Current.DisplayPrompt;
            var a = start < 0 ? text.Length : Math.Clamp(start, 0, text.Length);
            var b = Math.Clamp(end, a, text.Length);
            Edit(() => draft.Current = draft.Current.WithPrompt(text[..a] + variable + text[b..]));
            start = end = a + variable.Length;
        }
        void PreviewPrompt() => Run(Strings.PreviewPrompt, async () =>
            {
                if (promptPreview != null)
                {
                    promptPreview = null;
                    return;
                }
                if (string.IsNullOrWhiteSpace(form.CommitLanguage))
                    throw new ArgumentException(Strings.EnterAnOutputLanguage);
                var files = data?.Changes.Where(c => c.Staged).ToArray() ?? [];
                example = home || files.Length == 0;
                if (example)
                {
                    const string diff = "diff --git a/src/search.ts b/src/search.ts\n@@ -3 +3 @@\n-const limit = 10\n+const limit = 25";
                    promptPreview = draft.Current.Expand("main", ["src/search.ts"], diff, form.CommitLanguage);
                    return;
                }
                var prompt = new CommitPrompt(draft.Current, data!.Branch, form.CommitLanguage);
                promptPreview = prompt.Expand(await prompt.Prepare(repo!, files, lifetime.Token));
            });
        void SaveAll(Action? saved = null) =>
            Run(
                Strings.SaveSettings,
                async () =>
                {
                    if (!HasChanges())
                    {
                        Notify(ToastKind.Info, Strings.NoChangesToSave);
                        return;
                    }
                    Snapshot? refreshed;
                    string? warning;
                    var tab = 0;
                    try
                    {
                        if (failedSettings)
                            throw new IOException(Strings.CannotReadExistingSettingsSavingPaused);
                        var pending = form.SettingsDraft();
                        if (Changed(0) && !ValidAccent(form.Accent))
                            throw new ArgumentException(Strings.EnterAColorInRRGGBBFormat);
                        pending.AvatarUrls = form.AvatarUrls.Trim();
                        if (form.AvatarSource == AvatarSource.Custom)
                            AvatarProvider.Validate(pending.AvatarUrls);
                        if (!int.TryParse(cacheDays, out var days) || days is < 1 or > 365)
                            throw new ArgumentException(Strings.EnterAWholeNumberOfDaysFrom);
                        pending.AvatarCacheDays = days;
                        tab = 4;
                        if (!int.TryParse(interval, out var minutes) || minutes is < 1 or > 1440)
                        {
                            if (form.Sync.AutoFetch)
                                throw new ArgumentException(Strings.EnterAWholeNumberOfMinutesFrom);
                            minutes = prefs.Sync.FetchMinutes;
                        }
                        pending.Sync = form.Sync with { FetchMinutes = minutes };
                        tab = 2;
                        if (ServicesChanged())
                        {
                            if (string.IsNullOrWhiteSpace(form.CommitLanguage))
                                throw new ArgumentException(Strings.EnterAnOutputLanguage);
                            for (var i = 0; i < paths.Length; i++)
                            {
                                var active = i == form.Provider;
                                if (!ServiceChanged(i) && !(active && (form.Provider != prefs.Provider || i == 0 && key != apiKey)))
                                    continue;
                                try
                                {
                                    if (active)
                                        CommitGenerator.Validate(i, paths[i], models[i]);
                                    else
                                        CommitGenerator.ValidateService(i, paths[i], models[i]);
                                }
                                catch
                                {
                                    form.Provider = i;
                                    availableModels = [];
                                    throw;
                                }
                            }
                            pending.Language = form.Language.Trim();
                            (pending.ApiBase, pending.Codex, pending.Agy) = (paths[0].Trim(), paths[1].Trim(), paths[2].Trim());
                            (pending.Model, pending.CodexModel, pending.AgyModel) = (models[0].Trim(), models[1].Trim(), models[2].Trim());
                        }
                        if (TemplatesChanged())
                            draft.SaveTo(pending);
                        tab = 1;
                        if (git.ConfirmationNeeded && !git.ConfirmInsecure)
                            throw new ArgumentException(Strings.AcknowledgeTheRiskOfDisablingHTTPSVerification);
                        pending.GitPath = form.GitPath.Trim().Trim('"');
                        if (pending.WorktreeDirectory != prefs.WorktreeDirectory)
                            Repository.ResolveWorktreeDirectory(
                                data?.Worktrees.FirstOrDefault(t => t.Main && !t.Bare)?.Folder ?? git.Source?.Root ?? Environment.CurrentDirectory,
                                pending.WorktreeDirectory
                            );
                        if (pending.GitPath != prefs.GitPath)
                            git.Version = await GitInstallation.Version(pending.GitPath, lifetime.Token);
                        if (git.Source != null && git.Source != repo)
                            throw new InvalidOperationException(Strings.RepositoryChangedReopenSettings);
                        (refreshed, warning) = await SavePreferences(pending, git, key.Trim());
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (InPreferences && ex is not IOException)
                            Edit(() => section = tab);
                        throw;
                    }
                    // Keep the current page and selection while adopting the normalized values.
                    themeDraft = form = prefs.SettingsDraft();
                    git = git.AfterSave(form, refreshed);
                    interval = form.Sync.FetchMinutes.ToString();
                    cacheDays = form.AvatarCacheDays.ToString();
                    savedServices = SavedServices();
                    paths = [.. savedServices.Paths];
                    models = [.. savedServices.Models];
                    key = apiKey;
                    var selected = draft.Selected;
                    draft = new TemplateDraft(form);
                    draft.Select(selected);
                    if (warning == null)
                        Notify(ToastKind.Success, Strings.SettingsSaved);
                    else
                        Notify(ToastKind.Warning, Strings.PreferencesPageSettingsSavedRepositoryRefreshFailed, warning);
                    saved?.Invoke();
                },
                button: SaveSettingsKey
            );
        void Leave(Action? resume)
        {
            preferencesGuard = null;
            preferencesPrompt = null;
            Dismiss();
            if (resume != null)
                Root!.RequestAfterLayout(resume);
        }
        bool ConfirmLeave(Action? resume)
        {
            if (preferencesPrompt != null)
                return true;
            if (!HasChanges())
                return false;
            dropdown = Dropdown.None;
            void Exit() => Leave(resume);
            void SaveAndExit()
            {
                // On a validation error the original draft remains mounted, on the invalid page.
                StayInPreferences();
                SaveAll(Exit);
            }
            preferencesPrompt = () => ConfirmPreferencesExit(Exit, SaveAndExit);
            Invalidate();
            return true;
        }
        void ChangeSource(Action change) =>
            Change(() =>
            {
                change();
                availableModels = [];
                dropdown = Dropdown.None;
                filterModels = false;
            });
        void FetchModels() => RunAi(Strings.FetchingModels, async ct =>
            {
                dropdown = Dropdown.None;
                filterModels = false;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                var id = form.Provider;
                var items = await generator.ListModels(id, paths[id], id == 0 ? key : "", timeout.Token);
                ct.ThrowIfCancellationRequested();
                availableModels = items;
                if (items.Length > 0)
                    dropdown = Dropdown.Model;
            });
        Node AiCommit()
        {
            var id = form.Provider;
            var picker = new AwAUI.Controls.AutoCompleteBox
            {
                Key = "model" + id,
                Class = "modelPicker dropdown",
                AriaLabel = Strings.Model,
                Watermark = Strings.PreferencesPageSelectOrEnterAModel,
                Text = models[id],
                ItemsSource = availableModels,
                MaxDropDownHeight = 170,
                ItemFilter = (item, query) => !filterModels || item is string name && name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase),
                IsDropDownOpen = dropdown == Dropdown.Model,
                IsDropDownOpenChanged = open =>
                    Update(() =>
                    {
                        if (open && availableModels.Length > 0)
                            dropdown = Dropdown.Model;
                        else
                        {
                            if (dropdown == Dropdown.Model)
                                dropdown = Dropdown.None;
                            filterModels = false;
                        }
                    }),
                TextChanged = value =>
                {
                    if (models[id] == value)
                        return;
                    Change(() =>
                    {
                        models[id] = value;
                        filterModels = availableModels.Length > 0;
                    });
                },
            };
            var modelRow = Box(
                "line modelRow",
                picker,
                aiRequest == null
                    ? Btn(Strings.FetchModels, FetchModels, L.RefreshCw, "outline fetchModels")
                    : Btn(Strings.CancelRequest, () => aiRequest?.Cancel(), L.X, "outline cancelAi")
            );
            modelRow.OnClickCapture = e =>
            {
                if (availableModels.Length != 0)
                    return;
                for (var n = e.Target; n != null && n != e.CurrentTarget; n = n.Parent)
                    if (n.HasClass("aw-autocomplete-box-button"))
                    {
                        e.StopPropagation();
                        FetchModels();
                        return;
                    }
            };

            var addressInput = Txt(
                id == 0 ? "https://…/v1"
                    : id == 1 ? "codex"
                    : "agy",
                paths[id],
                v =>
                    ChangeSource(() =>
                    {
                        // Never send a previous service's session key to an edited address.
                        if (id == 0 && v.Trim() != paths[0].Trim())
                            key = "";
                        paths[id] = v;
                    }),
                "service" + id
            );
            var languageField = CommitLanguageField(form, Edit);

            var serviceFields =
                id == 0
                    ? new Node[]
                    {
                        Box(
                            "line aiFieldRow",
                            Box("column field aiFieldWide", T(Strings.OpenAICompatibleURL, "medium small"), addressInput),
                            Box(
                                "column field grow",
                                Box("line aiLabelRow", T(Strings.APIKey, "medium small"), T(Strings.ThisSessionOnly, "tiny muted")),
                                Txt(Strings.EnterAPIKey, key, v => ChangeSource(() => key = v), "key", secret: true)
                            )
                        ),
                        Box("line aiFieldRow", Box("column field aiFieldWide", T(Strings.Model, "medium small"), modelRow), languageField),
                    }
                    : new Node[]
                    {
                        Box(
                            "line aiFieldRow",
                            Box(
                                "column field aiFieldWide",
                                Box("line aiLabelRow", T(Strings.LocalCommand, "medium small"), T(Strings.Executable(CommitGenerator.Providers[id]), "tiny muted")),
                                addressInput
                            ),
                            languageField
                        ),
                        Box("column field", T(Strings.Model, "medium small"), modelRow),
                    };

            var serviceSection = Box(
                "column appearanceSection firstSection aiServiceSection",
                Box(
                    "line aiSectionHead",
                    T(Strings.AIProvider, "strong"),
                    Gap(),
                    ListBox("line opMethods aiProviderChoices", CommitGenerator.Providers.Select((s, i) => Strategy($"serviceOption serviceOption{i}", s, i == id, () =>
                                {
                                    if (i != id)
                                        ChangeSource(() => form.Provider = i);
                                })))
                )
            );
            foreach (var row in serviceFields)
                serviceSection.Children.Add(row);

            var current = draft.Current;
            var isDefault = draft.Selected == draft.Default;
            var defaultLabel = draft.Items[draft.Default].DisplayName.Trim();
            if (defaultLabel.Length == 0)
                defaultLabel = Strings.Untitled;
            void SetText(CommitTemplate value) => Change(() => draft.Current = value);
            var prompt = ScrollEditor(
                "edit promptEditor",
                new TextArea
                {
                    Class = "editorText",
                    Key = "prompt" + editVersion,
                    Value = current.DisplayPrompt,
                    Placeholder = Strings.DescribeTheFormatAndConventionsForCommits,
                    OnInput = e => SetText(draft.Current.WithPrompt(e.Value)),
                    OnSelectionChange = e =>
                    {
                        start = e.SelectionStart;
                        end = e.SelectionEnd;
                    },
                }
            );
            var selectorButton = DropdownButton(Dropdown.Template, "templateSelect", current.DisplayName, trailing: isDefault ? T(Strings.Default, "accent small") : null);
            selectorButton.AriaLabel = Strings.ChooseTemplate;
            var selector = DropdownField(
                Dropdown.Template,
                selectorButton,
                () =>
                    ListBox(
                        "templateChoices picker",
                        draft.Items.Select(
                            (t, i) =>
                                Hit(
                                    "choice" + (draft.Selected == i ? " on" : ""),
                                    () =>
                                    {
                                        CloseDropdown();
                                        Edit(() => draft.Select(i));
                                        RevealTemplate();
                                    },
                                    T(t.DisplayName, "grow"),
                                    i == draft.Default ? T(Strings.Default, "small muted") : null
                                )
                        )
                    ),
                "grow templatePicker"
            );
            var nameInput = Txt(Strings.EnterTemplateName, current.DisplayName, v => SetText(draft.Current.WithName(v)), "tplName" + editVersion);
            if (nameInput is Input tplInput)
                tplInput.AriaLabel = Strings.TemplateName;
            var defaultToggle = Hit(
                "line prefCheck defaultCheck" + (isDefault ? " isDefault" : ""),
                () => Edit(draft.SetDefault),
                Icon(isDefault ? L.CircleCheck : L.Circle, 15, isDefault ? "accent" : "muted"),
                T(isDefault ? Strings.PreferencesPageDefault : Strings.SetDefault, "small")
            );
            defaultToggle.AriaLabel = isDefault ? Strings.DefaultTemplate : Strings.SetAsDefaultTemplate;

            var promptCard = Box(
                "column promptCard",
                Box(
                    "line promptCardTop",
                    T(
                        promptPreview == null ? Strings.Prompt
                            : example ? Strings.FullPromptExample
                            : Strings.FullPromptStagedDiff,
                        "small medium"
                    ),
                    Gap(),
                    Btn(
                        promptPreview == null ? Strings.PreviewFullPrompt : Strings.BackToEditing,
                        PreviewPrompt,
                        promptPreview == null ? L.Eye : L.Pencil,
                        "flat accent promptPreview"
                    )
                ),
                promptPreview == null ? prompt : Box("promptDisplay scroll", T(promptPreview, "code wrap")),
                Box(
                    "line promptCardFoot",
                    promptPreview == null
                        ? Box(
                            "line varChips",
                            T(Strings.InsertVariable, "tiny muted"),
                            ListBox("line varChipList", new[] { "{{diff}}", "{{files}}", "{{branch}}", "{{language}}" }.Select(v => Btn(v, () => Insert(v), null, "variable")))
                        )
                        : Box("line", Icon(L.Info, 13, "muted"), T(Strings.PreviewIsGeneratedLocally, "tiny muted")),
                    Gap(),
                    promptPreview == null ? T(Strings.AppendedAutomaticallyIfIsMissing, "tiny muted promptCardHint") : null
                )
            );

            var sample = current.Example(form.CommitLanguage);
            var templateSection = Box(
                "column appearanceSection aiTemplateSection",
                Box(
                    "line aiSectionHead",
                    T(Strings.Templates, "strong"),
                    T(Strings.PreferencesPageDefault2 + defaultLabel, "tiny aiDefaultPill"),
                    Gap(),
                    Box(
                        "line aiTemplateActions",
                        Btn(Strings.PreferencesPageNew, () => Edit(() => draft.Add(false)), L.Plus, "outline newTemplate"),
                        Btn(Strings.TagActionsCopy, () => Edit(() => draft.Add(true)), L.Copy, "outline copyTemplate"),
                        draft.IsPreset
                            ? Btn(Strings.RestorePresets, () => Edit(draft.ResetOrRemove), L.RotateCcw, "outline resetTemplate")
                            : Btn(Strings.DeleteTemplate, () => Edit(draft.ResetOrRemove), L.Trash, "outline error removeTemplate")
                    )
                ),
                Box("line aiTemplateControls", selector, Box("grow templateName", nameInput), defaultToggle),
                promptCard,
                Box(
                    "line commitExample",
                    T(sample.Generic ? Strings.GenericCommitExample : Strings.CommitExample, "small medium accent commitExampleLabel"),
                    T(sample.Message, "small grow wrap selectable commitExampleMessage"),
                    sample.Language == form.CommitLanguage ? null : T(sample.Language, "tiny muted exampleLanguage")
                )
            );

            var page = Box("column scroll grow aiCommitPage", serviceSection, templateSection);
            page.Ref = aiCommitScroll;
            return page;
        }
        Node Page()
        {
            var labels = SectionLabels();
            var sidebar = Box("prefsNav");
            foreach (var i in new[] { 0, 1, 4, 2, 6, 7 })
            {
                var id = i;
                sidebar.Children.Add(
                    Hit(
                        "nav prefTab prefsTab" + id + (section == id ? " navHere" : ""),
                        () =>
                        {
                            Edit(() => section = id);
                            if (id == 1 && (git.OriginalGlobal == null || git.Version == null && form.GitPath == prefs.GitPath))
                                DetectGit(git);
                        },
                        section == i ? Box("navMarker") : null,
                        Icon(icons[i], 16),
                        T(labels[i], section == i ? "strong grow" : "medium grow"),
                        Changed(i) ? Box("prefsChanged") : null
                    )
                );
            }
            var content = section switch
            {
                0 => Appearance(form, Change, cacheDays, v => Change(() => cacheDays = v), ClearAvatars),
                6 => ShortcutSettings(form, Change),
                7 => AboutView(
                    showDeviconNotice,
                    () => Update(() => showDeviconNotice = !showDeviconNotice),
                    form.AutoCheckUpdates,
                    () => Change(() => form.AutoCheckUpdates = !form.AutoCheckUpdates)
                ),
                1 => GitConfiguration(git),
                2 => AiCommit(),
                4 => SyncSettings(
                    form.Sync,
                    v => Change(() => form.Sync = v),
                    syncRoot,
                    form.RepositoryPull(syncRoot),
                    v => Change(() => form.SetRepositoryPull(syncRoot!, v)),
                    interval,
                    v => Change(() => interval = v)
                ),
                _ => AiCommit(),
            };
            var dirty = HasChanges();
            var view = Box(
                "prefsPage",
                sidebar,
                Box(
                    "prefsContent grow",
                    Box("line", T(labels[section], "prefTitle"), Gap(), Tool(L.X, Strings.CloseSettings, Dismiss, "closePrefs")),
                    content,
                    Box(
                        "line prefsActions",
                        T(dirty ? Strings.UnsavedChanges : Strings.SaveChangesTogether, "small muted grow"),
                        Btn(Strings.Cancel, Dismiss, null, "outline cancelPrefs"),
                        Btn(SavingSettings ? Strings.Saving : Strings.SaveSettings, () => SaveAll(), L.Check, "primary savePrefs")
                    )
                )
            );
            view.OnKeyDownCapture = e =>
            {
                if (e.Key.Equals("s", StringComparison.OrdinalIgnoreCase) && e.HasPrimaryModifier && !e.IsComposing)
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    if (!e.IsRepeat)
                        SaveAll();
                }
            };
            return new AwAUI.Controls.Primitives.FocusScope
            {
                Active = true,
                Children = [view],
                OnMountAutoFocus = e =>
                {
                    e.PreventDefault();
                    Root!.FocusManager.GetTabOrder(e.Container).FirstOrDefault(item => item.HasClass("navHere"))?.Focus(new FocusOptions { PreventScroll = true });
                },
                OnUnmountAutoFocus = e =>
                {
                    // A sidebar or tab click can already have moved focus outside settings.
                    if (Root?.FocusManager.FocusedElement != null)
                        e.PreventDefault();
                },
            };
        }
        Show(PreferencesTitle, Page, kind: DialogKind.Preferences);
        themeDraft = form;
        showUpdates = () => Edit(() => section = 7);
        preferencesGuard = ConfirmLeave;
        if (section == 1)
            DetectGit(git);
        if (focusTemplates)
            RevealTemplate();
    }
}

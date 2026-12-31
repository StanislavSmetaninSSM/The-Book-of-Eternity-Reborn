using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmWorkers;
using BookOfEternityClient.UI;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private async Task ShowMainMenu()
    {
        await _audioService.PlayMainMenuMusicAsync();
        var options = await BuildMainMenuOptionsAsync();
        var selectedIndex = 0;
        var lastWidth = -1;
        var lastHeight = -1;
        var layout = MainMenuLayoutMode.Medium;
        var menuTop = 0;
        bool previousCursorVisible = false;
        var cursorVisibilityCaptured = false;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                previousCursorVisible = Console.CursorVisible;
                cursorVisibilityCaptured = true;
                Console.CursorVisible = false;
            }
            catch
            {
                cursorVisibilityCaptured = false;
            }
        }

        while (_isRunning)
        {
            var currentWidth = GetSafeConsoleWidth();
            var currentHeight = GetSafeConsoleHeight();
            if (currentWidth != lastWidth || currentHeight != lastHeight)
            {
                layout = GetMainMenuLayoutMode(currentWidth, currentHeight);
                menuTop = RenderMainMenuStaticFrame(options, selectedIndex, layout);
                RedrawMainMenuMenuArea(options, selectedIndex, layout, menuTop);
                WriteMainMenuObservation(options, selectedIndex, ConsoleE2EInputMode.Menu, "main-menu");
                lastWidth = currentWidth;
                lastHeight = currentHeight;
            }

            var key = _inputSource.ReadKey(intercept: true);
            var inputResult = ConsoleMainMenuInputHandler.Apply(key, selectedIndex, options.Count);
            selectedIndex = inputResult.SelectedIndex;
            var selectionChanged = inputResult.SelectionChanged;
            MainMenuOption? chosen = null;

            if (inputResult.ActivateSelection)
            {
                _audioService.PlayCue(AudioCue.MenuSelect);
                chosen = options[selectedIndex];
            }

            if (selectionChanged)
            {
                RedrawMainMenuMenuArea(options, selectedIndex, layout, menuTop);
                WriteMainMenuObservation(options, selectedIndex, ConsoleE2EInputMode.Menu, "main-menu");
                continue;
            }

            if (chosen == null)
                continue;

            try
            {
                if (cursorVisibilityCaptured)
                    Console.CursorVisible = previousCursorVisible;
            }
            catch
            {
                // Ignore cursor restore issues on exotic hosts.
            }

            if (chosen.Key == "continue_game")
            {
                await ContinueCurrentSessionFlow();
                return;
            }

            if (chosen.Key == "cancel_held_mortal_turn")
            {
                await CancelHeldMortalTurnFlowAsync(chosen.HeldCancellationCheckpoint);
                return;
            }

            if (chosen.Key == "new_game")
            {
                await NewGameFlow();
                return;
            }

            if (chosen.Key == "load_game")
            {
                await LoadGameFlow();
                return;
            }

            if (chosen.Key == "qte_practice")
            {
                await _qteSceneService.RunPracticeModeAsync();
                await _audioService.PlayMainMenuMusicAsync();
                options = await BuildMainMenuOptionsAsync();
                if (selectedIndex >= options.Count)
                    selectedIndex = Math.Max(0, options.Count - 1);
                try
                {
                    if (cursorVisibilityCaptured)
                        Console.CursorVisible = false;
                }
                catch
                {
                    // Ignore cursor visibility failures.
                }

                lastWidth = -1;
                lastHeight = -1;
                continue;
            }

            if (chosen.Key == "daren_showcase")
            {
                await _qteSceneService.RunDarenShowcaseModeAsync();
                await _audioService.PlayMainMenuMusicAsync();
                options = await BuildMainMenuOptionsAsync();
                if (selectedIndex >= options.Count)
                    selectedIndex = Math.Max(0, options.Count - 1);
                try
                {
                    if (cursorVisibilityCaptured)
                        Console.CursorVisible = false;
                }
                catch
                {
                    // Ignore cursor visibility failures.
                }

                lastWidth = -1;
                lastHeight = -1;
                continue;
            }

            if (chosen.Key == "options")
            {
                await OptionsMenu();
                await _audioService.PlayMainMenuMusicAsync();
                options = await BuildMainMenuOptionsAsync();
                if (selectedIndex >= options.Count)
                    selectedIndex = Math.Max(0, options.Count - 1);
                try
                {
                    if (cursorVisibilityCaptured)
                        Console.CursorVisible = false;
                }
                catch
                {
                    // Ignore cursor visibility failures.
                }

                lastWidth = -1;
                lastHeight = -1;
                continue;
            }

            if (chosen.Key == "about")
            {
                ShowAbout();
                options = await BuildMainMenuOptionsAsync();
                if (selectedIndex >= options.Count)
                    selectedIndex = Math.Max(0, options.Count - 1);
                try
                {
                    if (cursorVisibilityCaptured)
                        Console.CursorVisible = false;
                }
                catch
                {
                    // Ignore cursor visibility failures.
                }

                lastWidth = -1;
                lastHeight = -1;
                continue;
            }

            if (chosen.Key == "exit")
            {
                WriteMainMenuObservation(options, selectedIndex, ConsoleE2EInputMode.Exit, "exit");
                await _audioService.StopAllAsync();
                _isRunning = false;
                return;
            }
        }

        try
        {
            if (cursorVisibilityCaptured)
                Console.CursorVisible = previousCursorVisible;
        }
        catch
        {
            // Ignore cursor restore failures on shutdown.
        }
    }

    private void WriteMainMenuObservation(
        IReadOnlyList<MainMenuOption> options,
        int selectedIndex,
        ConsoleE2EInputMode inputMode,
        string slug)
    {
        var boundedIndex = options.Count == 0
            ? -1
            : Math.Clamp(selectedIndex, 0, options.Count - 1);
        var selectedOption = boundedIndex >= 0 ? options[boundedIndex] : null;
        var optionTitles = options.Select(option => option.Title).ToArray();
        var lines = new List<string>
        {
            _loc.T("main_menu_tagline"),
            _loc.T("main_menu_intro_body")
        };

        if (!string.IsNullOrWhiteSpace(_mainMenuSessionWarning))
            lines.Add(_mainMenuSessionWarning);

        if (selectedOption is not null)
            lines.Add($"{selectedOption.Title}: {selectedOption.Description}");

        RecordConsoleObservation(
            inputMode,
            _loc.T("app_title"),
            string.Join(Environment.NewLine, lines),
            optionTitles,
            selectedOption?.Title,
            slug);
    }

    private int RenderMainMenuStaticFrame(IReadOnlyList<MainMenuOption> options, int selectedIndex, MainMenuLayoutMode layout)
    {
        SpectreConsoleSafe.Clear();
        AnsiConsole.WriteLine();
        AnsiConsole.Write(BuildMainMenuHero(layout));
        try
        {
            return Math.Max(0, Console.CursorTop);
        }
        catch
        {
            return 0;
        }
    }

    private Spectre.Console.Rendering.IRenderable BuildMainMenuHero(MainMenuLayoutMode layout)
    {
        var sideMargin = layout == MainMenuLayoutMode.VeryCompact ? 1 : 2;
        var hero = new Grid();
        hero.AddColumn(new GridColumn());
        hero.AddRow(BuildMainMenuTitle(layout));
        hero.AddRow(ConsoleLayout.WithHorizontalMargin(
            new Rule("[bold cyan]✦ Возрождение ✦[/]").RuleStyle("cyan").Centered(),
            sideMargin));
        hero.AddRow(ConsoleLayout.WithHorizontalMargin(
            new Markup($"[italic grey]{Markup.Escape(_loc.T("main_menu_tagline"))}[/]"),
            sideMargin));

        if (layout == MainMenuLayoutMode.VeryCompact)
        {
            hero.AddRow(new Text(" "));
            hero.AddRow(ConsoleLayout.WithHorizontalMargin(BuildMainMenuStatusRenderable(layout), sideMargin));
            hero.AddRow(new Text(" "));
            return hero;
        }

        if (layout is MainMenuLayoutMode.Medium or MainMenuLayoutMode.Wide)
        {
            var introPanel = new Panel(new Markup(Markup.Escape(_loc.T("main_menu_intro_body"))))
            {
                Header = new PanelHeader($" ✨ {Markup.Escape(_loc.T("main_menu_intro_title"))} ", Justify.Center),
                Border = BoxBorder.Rounded,
                BorderStyle = new Style(Color.Cyan1),
                Padding = new Padding(2, 1),
                Expand = true
            };

            hero.AddRow(new Text(" "));
            hero.AddRow(ConsoleLayout.WithHorizontalMargin(introPanel, sideMargin));
        }

        hero.AddRow(new Text(" "));
        hero.AddRow(ConsoleLayout.WithHorizontalMargin(BuildMainMenuStatusRenderable(layout), sideMargin));
        hero.AddRow(new Text(" "));
        return hero;
    }

    private Spectre.Console.Rendering.IRenderable BuildMainMenuStatusRenderable(MainMenuLayoutMode layout)
    {
        var musicSummary = _stateManager.Settings.MusicEnabled
            ? $"{_stateManager.Settings.MusicVolume}%"
            : _loc.T("disabled");
        var soundSummary = _stateManager.Settings.SoundEnabled
            ? $"{_stateManager.Settings.SoundVolume}%"
            : _loc.T("disabled");

        if (_audioService.Status.Message.Length > 0)
            musicSummary += " · " + _audioService.Status.Message;

        if (layout == MainMenuLayoutMode.VeryCompact)
        {
            var compact = $"[grey]{Markup.Escape(_loc.T("opt_language"))}:[/] [yellow]{Markup.Escape(_stateManager.Settings.Language.ToUpperInvariant())}[/]  " +
                          $"[grey]{Markup.Escape(_loc.T("opt_difficulty"))}:[/] [green]{Markup.Escape(GetDifficultyLabel())}[/]  " +
                          $"[grey]{Markup.Escape(_loc.T("opt_music"))}:[/] [yellow]{Markup.Escape(musicSummary)}[/]  " +
                          $"[grey]{Markup.Escape(_loc.T("opt_sound"))}:[/] [yellow]{Markup.Escape(soundSummary)}[/]  " +
                          $"[grey]{Markup.Escape(_loc.T("opt_font_size"))}:[/] [yellow]{_stateManager.Settings.ConsoleFontSize}[/]";
            if (!string.IsNullOrWhiteSpace(_mainMenuSessionWarning))
                compact += $"\n[red]{Markup.Escape(_mainMenuSessionWarning)}[/]";
            return new Markup(compact);
        }

        var statusTable = new Table()
            .Border(TableBorder.None)
            .HideHeaders()
            .Expand()
            .AddColumn(new TableColumn("").NoWrap().Width(14))
            .AddColumn(new TableColumn("").NoWrap().Width(1))
            .AddColumn(new TableColumn(""));

        statusTable.AddRow(
            $"[grey]{Markup.Escape(_loc.T("opt_language"))}[/]",
            "[dim]:[/]",
            $"[bold yellow]{Markup.Escape(_stateManager.Settings.Language.ToUpperInvariant())}[/]");
        statusTable.AddRow(
            $"[grey]{Markup.Escape(_loc.T("opt_difficulty"))}[/]",
            "[dim]:[/]",
            $"[bold green]{Markup.Escape(GetDifficultyLabel())}[/]");
        statusTable.AddRow(
            $"[grey]{Markup.Escape(_loc.T("opt_music"))}[/]",
            "[dim]:[/]",
            $"[bold yellow]{Markup.Escape(musicSummary)}[/]");
        statusTable.AddRow(
            $"[grey]{Markup.Escape(_loc.T("opt_sound"))}[/]",
            "[dim]:[/]",
            $"[bold yellow]{Markup.Escape(soundSummary)}[/]");
        statusTable.AddRow(
            $"[grey]{Markup.Escape(_loc.T("opt_font_size"))}[/]",
            "[dim]:[/]",
            $"[bold yellow]{_stateManager.Settings.ConsoleFontSize}[/]");
        if (!string.IsNullOrWhiteSpace(_mainMenuSessionWarning))
        {
            statusTable.AddRow(
                "[grey]session[/]",
                "[dim]:[/]",
                $"[bold red]{Markup.Escape(_mainMenuSessionWarning)}[/]");
        }

        return new Panel(statusTable)
        {
            Header = new PanelHeader($" ⚙ {Markup.Escape(_loc.T("main_menu_status_title"))} ", Justify.Center),
            Border = layout == MainMenuLayoutMode.Compact ? BoxBorder.Ascii : BoxBorder.Rounded,
            BorderStyle = new Style(Color.Grey),
            Padding = layout == MainMenuLayoutMode.Compact ? new Padding(1, 0) : new Padding(2, 1),
            Expand = true
        };
    }

    private async Task<List<MainMenuOption>> BuildMainMenuOptionsAsync()
    {
        if (_blockedLoadContinuation is { } blocked)
        {
            _mainMenuSessionWarning = DescribeConsoleLoadOutcome(blocked);
            return
            [
                new MainMenuOption("about", _loc.T("about"), _loc.T("main_menu_about_desc"), "blue", 1),
                new MainMenuOption("exit", _loc.T("exit"), _loc.T("main_menu_exit_desc"), "red", 2)
            ];
        }
        _mainMenuSessionWarning = null;
        var options = new List<MainMenuOption>();
        var nextIndex = 1;

        if (await HasCurrentSessionAsync())
        {
            options.Add(new MainMenuOption(
                "continue_game",
                _loc.T("continue_game"),
                await BuildContinueDescriptionAsync(),
                "cyan1",
                nextIndex++));
        }

        options.AddRange(new[]
        {
            new MainMenuOption("new_game", _loc.T("new_game"), _loc.T("main_menu_new_desc"), "green", nextIndex++),
            new MainMenuOption("load_game", _loc.T("load_game"), _loc.T("main_menu_load_desc"), "cyan1", nextIndex++),
            new MainMenuOption("qte_practice", "Тренировка QTE", "Свободная тренировка быстрых сцен без наград и без изменения прохождения.", "purple", nextIndex++),
            new MainMenuOption("daren_showcase", "Вылазка Дарена", "Отдельное QTE-ограбление поместья с лучшим итогом для будущей новой игры.", "cyan1", nextIndex++),
            new MainMenuOption("options", _loc.T("options"), _loc.T("main_menu_options_desc"), "yellow", nextIndex++),
            new MainMenuOption("about", _loc.T("about"), _loc.T("main_menu_about_desc"), "blue", nextIndex++),
            new MainMenuOption("exit", _loc.T("exit"), _loc.T("main_menu_exit_desc"), "red", nextIndex)
        });

        if (options.Any(option => option.Key == "continue_game") &&
            await ReadHeldMortalCancellationMenuCandidateAsync() is { } held)
        {
            options.Add(new MainMenuOption("cancel_held_mortal_turn", "Отменить непринятый ход",
                "Отказаться от этого хода и восстановить состояние перед ним; предыдущие принятые ходы сохраняются.",
                "yellow", nextIndex + 1, held));
        }

        return options;
    }

    private async Task<bool> HasCurrentSessionAsync()
    {
        if (_blockedLoadContinuation is { } blocked)
        {
            _mainMenuSessionWarning = DescribeConsoleLoadOutcome(blocked);
            return false;
        }
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
            if (!_fs.FileExists("game_state/meta/soul_state.json"))
                return false;
            return await HasCurrentSessionCoreAsync();
        });
    }

    private async Task<bool> HasCurrentSessionCoreAsync()
    {
        try
        {
            var browserRecovery = await ClassifyBrowserRecoveryAsync();
            if (browserRecovery?.Phase == "staged") return true;
        }
        catch (Exception failure) when (failure is (InvalidOperationException or InvalidDataException or JsonException)
            && failure is not CoordinatedStatePublicationUncertainException)
        {
            _mainMenuSessionWarning = BrowserRecoveryMessage;
            return false;
        }
        await NormalizeRuntimeUiArtifactsAsync();
        await EnsureClientOwnedSystemFilesHealthyAsync(ordinaryEntry: true);
        var sessionHealth = await _criticalStateHealth.AssessCurrentSessionHealthAsync();
        if (sessionHealth.HasRecoverableSessionError)
        {
            _mainMenuSessionWarning = sessionHealth.UserMessage;
            return false;
        }

        var terminalSoulDissipationMessage = await TryReadTerminalSoulDissipationMessageAsync();
        if (!string.IsNullOrWhiteSpace(terminalSoulDissipationMessage))
        {
            _mainMenuSessionWarning =
                $"{terminalSoulDissipationMessage} Текущую сессию продолжить нельзя; загрузите сохранение через меню загрузки.";
            return false;
        }

        await _stateManager.RefreshGameStateAsync();
        return !string.IsNullOrWhiteSpace(_stateManager.CurrentState.SoulName) ||
               !string.IsNullOrWhiteSpace(_stateManager.CurrentState.SessionId);
    }

    private async Task<string?> TryReadTerminalSoulDissipationMessageAsync()
    {
        try
        {
            var json = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
            if (string.IsNullOrWhiteSpace(json) || JsonNode.Parse(json) is not JsonObject root)
                return null;

            if (root[AfterlifeSpiritualConflictState.TerminalGameOverProperty] is not JsonObject gameOver)
                return null;

            var state = AfterlifeSpiritualConflictState.GetNodeString(gameOver["state"]);
            var message = AfterlifeSpiritualConflictState.GetNodeString(gameOver["message"]);
            if (!string.Equals(state, AfterlifeSpiritualConflictState.TerminalSoulDissipationState, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(message, AfterlifeSpiritualConflictState.TerminalSoulDissipationMessage, StringComparison.Ordinal))
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(message)
                ? AfterlifeSpiritualConflictState.TerminalSoulDissipationMessage
                : message;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string> BuildContinueDescriptionAsync()
    {
        await RefreshRuntimeStateAsync();
        var state = _stateManager.CurrentState;
        var turnNumber = await DetectCurrentSessionTurnNumberAsync();

        var primaryName = !string.IsNullOrWhiteSpace(state.CharacterName)
            ? state.CharacterName
            : !string.IsNullOrWhiteSpace(state.SoulName)
                ? state.SoulName
                : _loc.T("main_menu_continue_desc");

        var realm = state.IsInShiningAbodePendingBootstrap
            ? "Сияющая Обитель (handoff)"
            : state.IsInShiningAbode
                ? _loc.T("realm_shining_abode")
            : state.IsInChaosSea
                ? _loc.T("realm_chaos_sea")
                : string.IsNullOrWhiteSpace(state.CurrentRealm)
                    ? _loc.T("realm_mortal")
                    : state.CurrentRealm;

        if (state.Incarnation > 0 && !state.IsInAfterlifeRealm)
            return $"{primaryName} • {realm} • {_loc.T("turn")} {turnNumber} • #{state.Incarnation}";

        return $"{primaryName} • {realm} • {_loc.T("turn")} {turnNumber}";
    }

    private Task<int> DetectCurrentSessionTurnNumberAsync() =>
        SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, _storyService.ReadLatestTurnAsync);

    /// <summary>
    /// Adopts the refreshed state's session and the maximum turn read from the current session's stories.
    /// The existing loading fallback creates a session identifier when the refreshed state has none.
    /// </summary>
    /// <returns>
    /// Completion after the story-derived runtime tuple is installed in the game loop.
    /// Existing participating session checks apply to the story reads.
    /// </returns>
    internal async Task BindCurrentSessionRuntimeFromRefreshedStateAsync()
    {
        var state = _stateManager.CurrentState;
        var sessionId = !string.IsNullOrWhiteSpace(state.SessionId)
            ? state.SessionId
            : Guid.NewGuid().ToString();
        var turnNumber = await DetectCurrentSessionTurnNumberAsync();
        _gameLoop.SetSession(sessionId, turnNumber);
    }

    private async Task ContinueCurrentSessionFlow()
    {
        if (!await HasCurrentSessionAsync())
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(_loc.T("continue_game_unavailable"))}[/]");
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(_loc.T("press_any_key"))}[/]");
            _inputSource.ReadKey(intercept: true);
            return;
        }

        var stagedBrowserRecovery = (await ClassifyBrowserRecoveryAsync())?.Phase == "staged";
        if (!stagedBrowserRecovery)
        {
            await NormalizeRuntimeUiArtifactsAsync();
            await RefreshRuntimeStateAsync();
        }
        else
            await WithPendingActionLeaseAsync(async lease =>
            {
                await _stateManager.RefreshGameStateReadOnlyAsync(lease);
                return true;
            });
        await BindCurrentSessionRuntimeFromRefreshedStateAsync();

        var restoredResponse = await BuildGameResponseFromFiles();
        _lastResponse = MergeWithLastResponse(restoredResponse);

        await EnterGameLoop();
    }

    private Spectre.Console.Rendering.IRenderable BuildMainMenuMenu(IReadOnlyList<MainMenuOption> options, int selectedIndex, MainMenuLayoutMode layout)
    {
        var sideMargin = layout == MainMenuLayoutMode.VeryCompact ? 1 : 2;
        var menuGrid = new Grid();
        menuGrid.AddColumn(new GridColumn());
        menuGrid.AddRow(ConsoleLayout.WithHorizontalMargin(
            new Markup($"[bold cyan]{Markup.Escape(_loc.T("main_menu_choice_title"))}[/]"),
            sideMargin));
        menuGrid.AddRow(new Text(" "));
        var showDescriptions = layout is MainMenuLayoutMode.Medium or MainMenuLayoutMode.Wide;
        var showGaps = layout is MainMenuLayoutMode.Medium or MainMenuLayoutMode.Wide;

        foreach (var option in options.Select((option, index) => (option, index)))
        {
            var isSelected = option.index == selectedIndex;
            var titleMarkup = isSelected
                ? $"[black on cyan1 bold]  ➤ {option.option.Index}. {Markup.Escape(option.option.Title)}  [/]"
                : $"[{option.option.AccentColor}]◆[/] [bold white]{option.option.Index}. {Markup.Escape(option.option.Title)}[/]";
            var descriptionMarkup = !showDescriptions
                ? null
                : isSelected
                    ? $"[black on cyan1]     {Markup.Escape(option.option.Description)}[/]"
                    : $"[dim]     {Markup.Escape(option.option.Description)}[/]";

            menuGrid.AddRow(new Markup(titleMarkup));
            if (!string.IsNullOrWhiteSpace(descriptionMarkup))
                menuGrid.AddRow(new Markup(descriptionMarkup));
            if (showGaps)
                menuGrid.AddRow(new Text(" "));
        }

        menuGrid.AddRow(new Markup(
            layout == MainMenuLayoutMode.VeryCompact
                ? $"[dim]  ↑/↓ • W/S • 1-{options.Count} • Enter[/]"
                : $"[dim]  ↑/↓ или W/S — выбор • 1-{options.Count} — быстрый выбор • Enter — подтвердить[/]"));
        return ConsoleLayout.WithHorizontalMargin(menuGrid, sideMargin);
    }

    private void RedrawMainMenuMenuArea(IReadOnlyList<MainMenuOption> options, int selectedIndex, MainMenuLayoutMode layout, int menuTop)
    {
        ClearConsoleRegion(menuTop);
        try
        {
            Console.SetCursorPosition(0, menuTop);
        }
        catch
        {
            // If the host rejects cursor positioning, fall back to full redraw.
            RenderMainMenuStaticFrame(options, selectedIndex, layout);
            return;
        }

        AnsiConsole.Write(BuildMainMenuMenu(options, selectedIndex, layout));
    }

    private Spectre.Console.Rendering.IRenderable BuildMainMenuTitle(MainMenuLayoutMode layout)
    {
        if (layout == MainMenuLayoutMode.Compact)
        {
            var compactTitle = new Panel(new Markup("[bold cyan]Book of Eternity[/]"))
            {
                Border = BoxBorder.Rounded,
                BorderStyle = new Style(Color.Cyan1),
                Padding = new Padding(2, 1),
                Expand = false
            };
            return ConsoleLayout.WithHorizontalMargin(compactTitle, 2);
        }

        if (layout == MainMenuLayoutMode.VeryCompact)
        {
            return ConsoleLayout.WithHorizontalMargin(
                new Markup("[bold cyan]Book of Eternity[/]"),
                1);
        }

        if (layout == MainMenuLayoutMode.Medium)
        {
            var top = new FigletText("Book of")
                .Color(Color.Cyan1)
                .Centered();
            var bottom = new FigletText("Eternity")
                .Color(Color.Cyan1)
                .Centered();
            var titleGrid = new Grid();
            titleGrid.AddColumn(new GridColumn());
            titleGrid.AddRow(ConsoleLayout.WithHorizontalMargin(top, 2));
            titleGrid.AddRow(ConsoleLayout.WithHorizontalMargin(bottom, 2));
            return titleGrid;
        }

        var titleFiglet = new FigletText("Book of Eternity")
            .Color(Color.Cyan1)
            .Centered();
        return ConsoleLayout.WithHorizontalMargin(titleFiglet, 2);
    }

    private static MainMenuLayoutMode GetMainMenuLayoutMode(int width, int height)
    {
        if (height < 30 || width < 90)
            return MainMenuLayoutMode.VeryCompact;
        if (width < 100)
            return MainMenuLayoutMode.Compact;
        if (width < 145 || height < 38)
            return MainMenuLayoutMode.Medium;
        return MainMenuLayoutMode.Wide;
    }

    private static int GetSafeConsoleWidth()
    {
        try
        {
            return Math.Max(80, Console.WindowWidth);
        }
        catch
        {
            return 120;
        }
    }

    private static int GetSafeConsoleHeight()
    {
        try
        {
            return Math.Max(24, Console.WindowHeight);
        }
        catch
        {
            return 40;
        }
    }

    private static void ClearConsoleRegion(int top)
    {
        try
        {
            var width = Math.Max(1, Console.WindowWidth);
            var height = Math.Max(0, Console.WindowHeight - top);
            for (var row = 0; row < height; row++)
            {
                Console.SetCursorPosition(0, top + row);
                Console.Write(new string(' ', width));
            }
        }
        catch
        {
            // Ignore console clearing failures; caller will still attempt redraw.
        }
    }

    private static bool TryMapMenuNumberSelection(ConsoleKeyInfo key, int optionsCount, out int index)
    {
        index = -1;

        int? numeric = key.Key switch
        {
            ConsoleKey.D1 or ConsoleKey.NumPad1 => 1,
            ConsoleKey.D2 or ConsoleKey.NumPad2 => 2,
            ConsoleKey.D3 or ConsoleKey.NumPad3 => 3,
            ConsoleKey.D4 or ConsoleKey.NumPad4 => 4,
            ConsoleKey.D5 or ConsoleKey.NumPad5 => 5,
            ConsoleKey.D6 or ConsoleKey.NumPad6 => 6,
            ConsoleKey.D7 or ConsoleKey.NumPad7 => 7,
            ConsoleKey.D8 or ConsoleKey.NumPad8 => 8,
            ConsoleKey.D9 or ConsoleKey.NumPad9 => 9,
            _ => null
        };

        if (!numeric.HasValue || numeric.Value > optionsCount)
            return false;

        index = numeric.Value - 1;
        return true;
    }

    private static bool TryAppendMenuNumberSelection(
        ConsoleKeyInfo key,
        int optionsCount,
        ref string numberBuffer,
        out int index)
    {
        index = -1;
        if (!TryGetMenuDigit(key, out var digit))
        {
            numberBuffer = string.Empty;
            return false;
        }

        var candidate = numberBuffer + digit.ToString(CultureInfo.InvariantCulture);
        if (TryMapBufferedMenuNumberSelection(candidate, optionsCount, out index))
        {
            numberBuffer = candidate;
            return true;
        }

        if (digit > 0 && digit <= optionsCount)
        {
            numberBuffer = digit.ToString(CultureInfo.InvariantCulture);
            index = digit - 1;
            return true;
        }

        numberBuffer = string.Empty;
        return false;
    }

    private static bool TryMapBufferedMenuNumberSelection(string? numberBuffer, int optionsCount, out int index)
    {
        index = -1;
        if (string.IsNullOrWhiteSpace(numberBuffer) ||
            !int.TryParse(numberBuffer, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric) ||
            numeric < 1 ||
            numeric > optionsCount)
        {
            return false;
        }

        index = numeric - 1;
        return true;
    }

    private static bool TryGetMenuDigit(ConsoleKeyInfo key, out int digit)
    {
        digit = key.Key switch
        {
            ConsoleKey.D0 or ConsoleKey.NumPad0 => 0,
            ConsoleKey.D1 or ConsoleKey.NumPad1 => 1,
            ConsoleKey.D2 or ConsoleKey.NumPad2 => 2,
            ConsoleKey.D3 or ConsoleKey.NumPad3 => 3,
            ConsoleKey.D4 or ConsoleKey.NumPad4 => 4,
            ConsoleKey.D5 or ConsoleKey.NumPad5 => 5,
            ConsoleKey.D6 or ConsoleKey.NumPad6 => 6,
            ConsoleKey.D7 or ConsoleKey.NumPad7 => 7,
            ConsoleKey.D8 or ConsoleKey.NumPad8 => 8,
            ConsoleKey.D9 or ConsoleKey.NumPad9 => 9,
            _ => -1
        };

        return digit >= 0;
    }

    private string GetDifficultyLabel() => _stateManager.Settings.Difficulty switch
    {
        "hard" => _loc.T("difficulty_hard"),
        "impossible" => _loc.T("difficulty_impossible"),
        _ => _loc.T("difficulty_normal")
    };

    private string PromptTextInput(
        string promptMarkup,
        string? defaultValue = null,
        bool allowEmpty = true,
        string? emptyError = null,
        bool preserveNewlines = false)
    {
        return TextComposer.Read(
            _textComposerConsole,
            _clipboardService,
            new TextComposerOptions
            {
                PromptMarkup = promptMarkup,
                DefaultValue = defaultValue,
                AllowEmpty = allowEmpty,
                EmptyError = emptyError,
                PreserveNewlines = preserveNewlines
            });
    }

    private string PromptGuardianCreationMode()
    {
        var createGuardian = _loc.T("create_guardian");
        var chooseGuardian = _loc.T("choose_guardian");

        while (true)
        {
            AnsiConsole.MarkupLine("[cyan]Выберите способ создания Хранителя:[/]");
            AnsiConsole.MarkupLine($"[cyan]1[/]. {Markup.Escape(createGuardian)}");
            AnsiConsole.MarkupLine($"[cyan]2[/]. {Markup.Escape(chooseGuardian)}");

            var input = PromptAgentConsoleMenuSelection(
                "[cyan]>[/]",
                "Новая игра: способ Хранителя",
                $"Выберите, создать нового Хранителя по описанию или выбрать готового системного Хранителя.\n\n1. {createGuardian}\n2. {chooseGuardian}",
                "new-game-guardian-mode",
                [createGuardian, chooseGuardian],
                optionInputValues: ["1", "2"]).Trim();
            if (input == "1" || input.Equals(createGuardian, StringComparison.OrdinalIgnoreCase))
                return createGuardian;
            if (input == "2" || input.Equals(chooseGuardian, StringComparison.OrdinalIgnoreCase))
                return chooseGuardian;

            AnsiConsole.MarkupLine("[red]Введите 1 или 2.[/]");
        }
    }

    private int PromptGuardianPresetChoice(
        IReadOnlyList<SystemGuardianLibraryService.SystemGuardianPresetDescriptor> presets,
        string userDir)
    {
        var openFolderIndex = presets.Count + 1;
        var backIndex = presets.Count + 2;

        while (true)
        {
            AnsiConsole.MarkupLine("[cyan]Выберите извечного Хранителя:[/]");
            for (var index = 0; index < presets.Count; index++)
            {
                var preset = presets[index];
                var details = string.Join(" • ", new[]
                    {
                        preset.Domain,
                        preset.Archetype,
                        preset.Tone
                    }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
                var suffix = string.IsNullOrWhiteSpace(details)
                    ? ""
                    : $" [dim]({Markup.Escape(details)})[/]";
                AnsiConsole.MarkupLine($"[cyan]{index + 1}[/]. {Markup.Escape(preset.DisplayName)}{suffix}");
            }

            AnsiConsole.MarkupLine($"[cyan]{openFolderIndex}[/]. Открыть папку пользовательских извечных хранителей");
            AnsiConsole.MarkupLine($"[cyan]{backIndex}[/]. {Markup.Escape(_loc.T("back"))}");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(userDir)}[/]");

            var choiceOptions = Enumerable.Range(1, presets.Count)
                .Select(index => index.ToString(CultureInfo.InvariantCulture))
                .Concat(new[]
                {
                    openFolderIndex.ToString(CultureInfo.InvariantCulture),
                    backIndex.ToString(CultureInfo.InvariantCulture)
                })
                .ToArray();
            var choiceLabels = presets
                .Select(preset => preset.DisplayName)
                .Concat(new[]
                {
                    "Открыть папку пользовательских извечных хранителей",
                    _loc.T("back")
                })
                .ToArray();
            var input = PromptAgentConsoleMenuSelection(
                "[cyan]>[/]",
                "Выбор системного хранителя",
                $"Выберите номер системного Хранителя, откройте папку пресетов или вернитесь назад.\n\n{string.Join("\n", presets.Select((preset, index) => $"{index + 1}. {preset.DisplayName} — {preset.Summary}"))}\n{openFolderIndex}. Открыть папку пользовательских извечных хранителей\n{backIndex}. Назад",
                "new-game-system-guardian-preset",
                choiceLabels,
                optionInputValues: choiceOptions).Trim();
            if (!int.TryParse(input, out var choice))
            {
                AnsiConsole.MarkupLine("[red]Введите номер пункта.[/]");
                continue;
            }

            if (choice >= 1 && choice <= presets.Count)
                return choice - 1;
            if (choice == openFolderIndex)
                return -2;
            if (choice == backIndex)
                return -1;

            AnsiConsole.MarkupLine("[red]Такого пункта нет.[/]");
        }
    }

    // ═══════════════════════════════════════════════
    // NEW GAME FLOW
    // ═══════════════════════════════════════════════

    private async Task NewGameFlow()
    {
        SpectreConsoleSafe.Clear();
        AnsiConsole.Write(new Rule("[cyan]🌟 Новая Игра[/]").RuleStyle("cyan"));
        AnsiConsole.WriteLine();

        // Step 1: Soul name
        var soulName = PromptAgentConsoleTextInput(
            $"[cyan]{_loc.T("enter_soul_name")}[/]",
            "Новая игра: имя души",
            "Введите имя души. Это постоянное имя сущности в посмертии, которое будет использоваться в общении с Хранителями.",
            "new-game-soul-name",
            allowEmpty: false,
            emptyError: "Имя не может быть пустым");
        var soulFormDescription = SoulIdentityService.NormalizeSoulFormDescription(
            PromptAgentConsoleTextInput(
                $"[cyan]{_loc.T("enter_soul_form_description")}[/]",
                "Новая игра: форма души",
                "Опишите форму души: человеческий силуэт, пол, образ, особенности света или иные черты. Это ролеплейное описание можно будет менять позже.",
                "new-game-soul-form",
                allowEmpty: false,
                emptyError: "Описание формы души не может быть пустым",
                preserveNewlines: true));

        AnsiConsole.WriteLine();

        // Step 2: Guardian
        var guardianChoice = PromptGuardianCreationMode();

        JsonObject pendingGuardianCreation;
        SystemGuardianLibraryService.SystemGuardianPresetDescriptor? selectedSystemGuardianPreset = null;
        if (guardianChoice == _loc.T("create_guardian"))
        {
            var guardianDescription = PromptAgentConsoleTextInput(
                $"[cyan]{_loc.T("guardian_prompt")}[/]",
                "Новая игра: свой Хранитель",
                "Опишите Хранителя, с которым душа начнёт путь: домен, характер, обитель, отношение к душе и тон будущих сцен.",
                "new-game-freeform-guardian",
                allowEmpty: false,
                emptyError: "Описание не может быть пустым",
                preserveNewlines: true);
            pendingGuardianCreation = _systemGuardianLibraryService.BuildFreeformPendingGuardianCreationNode(guardianDescription, soulName);
        }
        else
        {
            var selectedPreset = await PromptSystemGuardianPresetSelectionAsync();
            if (selectedPreset == null)
                return;

            selectedSystemGuardianPreset = selectedPreset;
            pendingGuardianCreation = _systemGuardianLibraryService.BuildPendingGuardianCreationNode(selectedPreset, soulName);
        }

        var initializationCompleted = false;
        try
        {
            // Step 3: Enter the Chaos Sea — NO character/world description at this point.
            // The same immutable generation owns bootstrap and the first GM response.
            var sessionGeneration = await InitializeChaosSea(
                soulName,
                soulFormDescription,
                pendingGuardianCreation,
                selectedSystemGuardianPreset);
            initializationCompleted = true;
            var initialTurnAccepted = await SessionOperationContext.RunBoundAsync(
                _fs, sessionGeneration, WaitForGmResponse);
            if (!initialTurnAccepted)
                return;
        }
        catch (SessionReplacedException ex)
        {
            _logger.LogInformation(
                ex,
                "Начальная сессия была заменена во время GM repair; новая сессия сохранена без очистки и rollback старого запуска.");
            await RebindRuntimeAfterSessionReplacementAsync();
            return;
        }
        catch (InvalidDataException ex) when (!initializationCompleted)
        {
            _logger.LogWarning(ex, "Fresh-game initialization was not confirmed; no initial GM wait was entered.");
            AnsiConsole.MarkupLine("[yellow]Подготовка первого хода не завершена. Ожидание ответа не начато; проверьте состояние книги перед повторным запуском.[/]");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(_loc.T("press_any_key"))}[/]");
            _inputSource.ReadKey(intercept: true);
            return;
        }

        // Enter game loop in Chaos Sea phase
        await EnterGameLoop();
    }

    /// <summary>
    /// Initialize a new game in the Chaos Sea (afterlife hub).
    /// No mortal character or world is created yet — that happens when the player incarnates.
    /// </summary>
    private async Task<string> InitializeChaosSea(
        string soulName,
        string soulFormDescription,
        JsonObject pendingGuardianCreation,
        SystemGuardianLibraryService.SystemGuardianPresetDescriptor? selectedSystemGuardianPreset = null)
    {
        // Generate session ID once — used for both chat_log.json and GameLoop
        var sessionId = Guid.NewGuid().ToString();
        DarenRewardGrantResult? darenNewGameGrant = null;
        var bootstrapGuardianName =
            selectedSystemGuardianPreset?.DisplayName ??
            pendingGuardianCreation["presetDisplayName"]?.GetValue<string>() ??
            pendingGuardianCreation["description"]?.GetValue<string>() ??
            "будущий Хранитель";
        var bootstrapAbodeName = selectedSystemGuardianPreset?.AbodeName ?? "первая Обитель Хранителя";
        string sessionGeneration;
        await using (var lifecycleLease = await _fs.AcquireReplacementLifecycleLeaseAsync())
            sessionGeneration = await _fs.ClearGameStateAsync(lifecycleLease);

        await SessionOperationContext.RunBoundAsync(_fs, sessionGeneration, async () =>
        {

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots12)
            .SpinnerStyle(Style.Parse("cyan"))
            .StartAsync(_loc.T("soul_awakens"), async ctx =>
            {
                _afterlifeArchiveCandidateService.Clear();

                // Initialize soul state — realm is Chaos Sea
                var soulState = new JsonObject
                {
                    ["soulName"] = soulName,
                    ["soulFormDescription"] = soulFormDescription,
                    ["previousSoulNames"] = new JsonArray(),
                    ["currentRealm"] = "Chaos Sea",
                    ["currentIncarnation"] = 0, // Not yet incarnated
                    ["enlightenment"] = new JsonObject
                    {
                        ["currentTier"] = "Новичок",
                        ["experience"] = 0,
                        ["level"] = 0
                    },
                    ["inkFeathers"] = new JsonObject
                    {
                        ["current"] = 0,
                        ["total"] = 0
                    },
                    ["soulRelics"] = new JsonObject
                    {
                        ["equipped"] = new JsonArray(),
                        ["stored"] = new JsonArray()
                    },
                    ["afterlifeArchive"] = new JsonObject
                    {
                        ["stored"] = new JsonArray()
                    },
                    ["livesHistory"] = new JsonArray(),
                    ["pendingMemoryLegacy"] = null,
                    [AfterlifeSpiritualConflictState.SoulStateProfileProperty] = AfterlifeSpiritualConflictState.CreateDefaultCombatProfile()
                };
                // The Daren service writes clientRewardGrants.darenQteShowcase before the fresh soul state is saved.
                darenNewGameGrant = new DarenQteRewardProfileService(_fs)
                    .ApplyBestRewardToNewSoulStateAsync(soulState)
                    .GetAwaiter()
                    .GetResult();

                // Initialize guardian. New Game guardian seeds are client-owned so the first GM turn can
                // focus on the scene instead of repairing technical materialization contracts.
                var guardian = selectedSystemGuardianPreset != null
                    ? _systemGuardianLibraryService.BuildCanonicalGuardianRootForFreshNewGame(
                        selectedSystemGuardianPreset,
                        soulName,
                        turnNumber: 1,
                        createdAtUtc: DateTimeOffset.UtcNow)
                    : _systemGuardianLibraryService.BuildCanonicalGuardianRootForFreshNewGame(
                        pendingGuardianCreation["description"]?.GetValue<string>() ?? string.Empty,
                        soulName,
                        turnNumber: 1,
                        createdAtUtc: DateTimeOffset.UtcNow);
                var guardianProfileRoot = selectedSystemGuardianPreset != null
                    ? _systemGuardianLibraryService.BuildAfterlifeEntityProfileRootForFreshNewGame(
                        selectedSystemGuardianPreset,
                        soulName,
                        turnNumber: 1,
                        createdAtUtc: DateTimeOffset.UtcNow)
                    : _systemGuardianLibraryService.BuildAfterlifeEntityProfileRootForFreshNewGame(
                        pendingGuardianCreation["description"]?.GetValue<string>() ?? string.Empty,
                        soulName,
                        turnNumber: 1,
                        createdAtUtc: DateTimeOffset.UtcNow);

                await _systemGuardianLibraryService.SeedElyaraForFreshNewGameAsync(guardian, guardianProfileRoot,
                    soulName, turn: 1, createdAt: DateTimeOffset.UtcNow, selected: selectedSystemGuardianPreset);

                WriteInitialGuardianProjectTrackerStateAsync().Wait();

                // Fresh generation has no accepted item/wound identities or history.
                // Seed their current empty authorities before the first rollback baseline.
                _fs.WriteFileAtomicAsync(MortalItemIdentityState.StatePath,
                    MortalItemIdentityState.CreateEmptyRoot().ToJsonString(JsonOpts)).Wait();
                _fs.WriteFileAtomicAsync(WoundIdentityState.StatePath,
                    "{\"schemaVersion\":1,\"entries\":[]}").Wait();
                _fs.WriteFileAtomicAsync(WoundHistoryState.HistoryPath,
                    "{\"schemaVersion\":1,\"nextOrdinal\":1,\"transitions\":[]}").Wait();

                // Initialize session
                var chatLog = new
                {
                    sessionId,
                    language = "Russian",
                    turns = Array.Empty<object>()
                };
                _fs.WriteFileAtomicAsync("game_state/history/chat_log.json",
                    JsonSerializer.Serialize(chatLog, JsonOpts)).Wait();

                var achievementsState = new
                {
                    unlockedAchievements = Array.Empty<object>(),
                    trackedProgress = Array.Empty<object>(),
                    stats = new
                    {
                        totalUnlocked = 0,
                        byCategory = new
                        {
                            combat = 0,
                            exploration = 0,
                            story = 0,
                            social = 0,
                            crafting = 0,
                            meta = 0,
                            death = 0,
                            secret = 0
                        },
                        byRarity = new
                        {
                            common = 0,
                            uncommon = 0,
                            rare = 0,
                            epic = 0,
                            legendary = 0
                        }
                    }
                };
                _fs.WriteFileAtomicAsync("game_state/meta/achievements.json",
                    JsonSerializer.Serialize(achievementsState, JsonOpts)).Wait();

                foreach (var bootstrapFile in ChaosSeaBootstrapStateBuilder.BuildFreshNewGameFiles(
                             soulName,
                             soulFormDescription,
                             bootstrapGuardianName,
                             bootstrapAbodeName,
                             DateTimeOffset.UtcNow))
                {
                    _fs.WriteFileAtomicAsync(bootstrapFile.Key, bootstrapFile.Value.ToJsonString(JsonOpts)).Wait();
                }

                var resourceBootstrap = ResourceBootstrapStateBuilder.BuildPristine();
                if (!resourceBootstrap.IsValid ||
                    resourceBootstrap.Definitions == null ||
                    resourceBootstrap.State == null ||
                    resourceBootstrap.History == null)
                {
                    throw new InvalidDataException(
                        "Fresh game resource bootstrap failed: " +
                        string.Join(
                            "; ",
                            resourceBootstrap.Issues.Select(static issue =>
                                issue.Code ?? issue.Message)));
                }
                var ownerAuthority = CanonicalResourceQuartetTransaction
                    .ComposeExplicitBootstrapAsync(
                        resourceBootstrap.Definitions,
                        resourceBootstrap.State,
                        resourceBootstrap.History,
                        new AfterlifeOwnerResourceAcceptedState(
                            Profiles: guardianProfileRoot,
                            SoulState: soulState,
                            Guardians: guardian),
                        _fs.ReadFileAsync)
                    .GetAwaiter()
                    .GetResult();
                if (!ownerAuthority.IsValid ||
                    ownerAuthority.CanonicalAuthorityJson == null)
                {
                    throw new InvalidDataException(
                        "Fresh game resource owner-authority bootstrap failed: " +
                        string.Join(
                            "; ",
                            ownerAuthority.Issues.Select(static issue =>
                                issue.Code ?? issue.Message)));
                }
                var resourceWrites = new List<CoordinatedStateWriteHelper.PlannedWrite>
                {
                    new CoordinatedStateWriteHelper.PlannedWrite(
                        ResourceMaterializationContract.DefinitionsPath,
                        ownerAuthority.BeforeImages[
                            ResourceMaterializationContract.DefinitionsPath],
                        ownerAuthority.Definitions.ToCanonicalJson(),
                        RequireCurrentBaseline: true),
                    new CoordinatedStateWriteHelper.PlannedWrite(
                        ResourceMaterializationContract.StatePath,
                        ownerAuthority.BeforeImages[
                            ResourceMaterializationContract.StatePath],
                        ownerAuthority.StateAfterImage!.ToCanonicalJson(),
                        RequireCurrentBaseline: true),
                    new CoordinatedStateWriteHelper.PlannedWrite(
                        ResourceMaterializationContract.HistoryPath,
                        ownerAuthority.BeforeImages[
                            ResourceMaterializationContract.HistoryPath],
                        ownerAuthority.HistoryAfterImage!.ToCanonicalJson(),
                        RequireCurrentBaseline: true)
                };
                foreach (var (path, afterImage) in ownerAuthority.OwnerAfterImages)
                {
                    resourceWrites.Add(new CoordinatedStateWriteHelper.PlannedWrite(
                        path,
                        ownerAuthority.BeforeImages[path],
                        afterImage.ToJsonString(JsonOpts),
                        RequireCurrentBaseline: true));
                }
                CanonicalResourceQuartetTransaction.AddAuthorityWriteAndGlobalGuards(
                    resourceWrites,
                    ownerAuthority.QuartetProjection!);
                if (!CoordinatedStateWriteHelper.TryCommitAsync(
                        _fs,
                        resourceWrites.ToArray())
                        .GetAwaiter()
                        .GetResult())
                {
                    throw new IOException(
                        "Fresh game resource quartet changed during atomic bootstrap publication.");
                }

                var playerChronicle = new
                {
                    entries = Array.Empty<object>()
                };
                _fs.WriteFileAtomicAsync("lore/chaos_sea/player_chronicle.json",
                    JsonSerializer.Serialize(playerChronicle, JsonOpts)).Wait();
            });

        _gameLoop.SetSession(sessionId, 0);
        await RefreshRuntimeStateAsync();

        // A failed settings outcome must leave the entire initialization scope.
        await RequireInitialSettingsReadyAsync();

        var guardianRequestLabel =
            pendingGuardianCreation["presetDisplayName"]?.GetValue<string>() ??
            pendingGuardianCreation["description"]?.GetValue<string>() ??
            "неизвестный Хранитель";
        var darenGrantSummary = darenNewGameGrant?.Granted == true
            ? $" Бонус Дарена из итога «{darenNewGameGrant.TierName}»: +{darenNewGameGrant.InkFeatherBonus} Чернильных Перьев уже применён к новой душе."
            : string.Empty;

        // Send initial turn to GM — soul awakens in the Chaos Sea, not in a mortal world
        var firstAction = $"Душа по имени «{soulName}» пробуждается в Море Хаоса. " +
                          $"Хранитель: {guardianRequestLabel}. " +
                          darenGrantSummary +
                          "Опиши обитель Хранителя и первую встречу с ним. " +
                          "Это начало нового пути — душа ещё не воплотилась в смертную жизнь.";

        var request = new TurnRequest
        {
            SessionId = _gameLoop.SessionId,
            TurnNumber = 1,
            PlayerAction = firstAction,
            Timestamp = DateTime.UtcNow.ToString("o"),
            GameMode = "normal",
            SystemReminder = await BuildTurnSystemReminderAsync(maintainLegacyTurnSettings: false)
        };
        AttachFreshDiceAndGacha(request);
        request.ProgressionControl = await _progressionSchedule.BuildControlForNextTurnAsync();
        var rollbackBackups = await CreatePreTurnBackup(request.RequestId);
        await CreateCanonicalBaselineSnapshotAsync(request, rollbackBackups, sourceLabel: "первого описания Моря Хаоса");

        ClearTransientOutputFiles();
        await _fs.WriteFileAtomicAsync("input/turn_request.json",
            JsonSerializer.Serialize(request, JsonOpts));

        AnsiConsole.MarkupLine($"[green]🌊 {_loc.T("soul_awakens")}[/]");
        if (darenNewGameGrant?.Granted == true)
            AnsiConsole.MarkupLine($"[green]{Markup.Escape(darenNewGameGrant.PlayerMessage)}[/]");
        });
        return sessionGeneration;
    }

    private async Task WriteInitialGuardianProjectTrackerStateAsync()
    {
        var root = new JsonObject
        {
            ["activeProjects"] = new JsonArray(),
            ["completedProjects"] = new JsonArray(),
            ["temporaryProjectModifiers"] = new JsonArray()
        };

        await _fs.WriteFileAtomicAsync(GuardianProjectState.TrackerPath, root.ToJsonString(JsonOpts));
    }

    /// <summary>
    /// Handles the transition from Chaos Sea → Mortal Life through the Soul Gates.
    /// Player configures their mortal incarnation here.
    /// </summary>
    private async Task HandleIncarnation()
    {
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
        await InvokeSessionFinalizationCheckpointAsync(
            SessionFinalizationCheckpoint.IncarnationOperationBound);
        await _fs.VerifyCurrentSessionOperationAsync();
        SpectreConsoleSafe.Clear();

        // Soul Gates banner
        var gateFiglet = new FigletText("Soul Gates")
            .Color(Color.Gold1)
            .Centered();
        AnsiConsole.Write(gateFiglet);
        AnsiConsole.Write(new Rule("[gold1]✦ Врата Души ✦[/]").RuleStyle("gold1"));
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[yellow]Вы стоите перед Вратами Души — порталом в мир смертных.[/]");
        AnsiConsole.MarkupLine("[dim]Настройте своё будущее воплощение перед входом.[/]");
        AnsiConsole.WriteLine();

        var incarnationBlockers = await CollectIncarnationBlockersAsync();
        if (incarnationBlockers.Count > 0)
        {
            AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", new[]
            {
                "Нельзя войти в новую смертную жизнь, пока остаются незакрытые загробные контракты.",
                string.Empty,
                string.Join("\n", incarnationBlockers.Select(item => $"• {item}")),
                string.Empty,
                "Сначала дождитесь явного закрытия GM или почините повреждённый pending contract."
            })))
            {
                Header = new PanelHeader(" Врата Души ", Justify.Center),
                Border = BoxBorder.Double,
                BorderStyle = new Style(Color.Red),
                Padding = new Padding(2, 1),
                Expand = true
            });
            _ = _inputSource.ReadKey(intercept: true);
            return;
        }

        // Character description
        AnsiConsole.MarkupLine("[cyan]Опишите персонажа в смертной жизни:[/]");
        AnsiConsole.MarkupLine("[dim](Раса, класс, внешность, предыстория... или оставьте пустым)[/]");
        var charDesc = PromptAgentConsoleTextInput(
            "[cyan]Персонаж:[/]",
            "Врата Души: персонаж",
            "Опишите будущего смертного персонажа: расу, занятие, внешность, предысторию. Можно оставить пустым, тогда Хранитель выберет сам.",
            "incarnation-character-description",
            allowEmpty: true,
            preserveNewlines: true);

        AnsiConsole.WriteLine();

        // World description
        AnsiConsole.MarkupLine("[cyan]Опишите мир, в который хотите воплотиться:[/]");
        AnsiConsole.MarkupLine("[dim](Жанр, сеттинг, особенности... или оставьте пустым — Хранитель выберет)[/]");
        var worldDesc = PromptAgentConsoleTextInput(
            "[cyan]Мир:[/]",
            "Врата Души: мир",
            "Опишите мир для новой жизни: жанр, эпоху, тон, важные ограничения или желаемые особенности. Можно оставить пустым.",
            "incarnation-world-description",
            allowEmpty: true,
            preserveNewlines: true);

        AnsiConsole.WriteLine();

        // Starting circumstances
        AnsiConsole.MarkupLine("[cyan]Обстоятельства начала (необязательно):[/]");
        AnsiConsole.MarkupLine("[dim](Где вы появляетесь? Что происходит вокруг?)[/]");
        var circumstances = PromptAgentConsoleTextInput(
            "[cyan]Обстоятельства:[/]",
            "Врата Души: начало",
            "Опишите стартовую сцену новой жизни: где персонаж появляется и что происходит вокруг. Можно оставить пустым.",
            "incarnation-starting-circumstances",
            allowEmpty: true,
            preserveNewlines: true);

        var pendingSetupBeforeRaw = await _fs.ReadFileAsync(WorldDirectiveService.PendingSetupPath);
        if (TryDescribeMalformedPendingWorldSetup(pendingSetupBeforeRaw, out var malformedPendingSetup))
        {
            AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", new[]
            {
                "Нельзя войти в новую смертную жизнь, пока pending world setup повреждён.",
                string.Empty,
                $"• {WorldDirectiveService.PendingSetupPath}: {malformedPendingSetup}",
                string.Empty,
                "Сначала откройте /world_setup и исправьте или явно очистите этот client-owned setup. /incarnate не перезаписывает повреждённый контракт молча."
            })))
            {
                Header = new PanelHeader(" Врата Души ", Justify.Center),
                Border = BoxBorder.Double,
                BorderStyle = new Style(Color.Red),
                Padding = new Padding(2, 1),
                Expand = true
            });
            _ = _inputSource.ReadKey(intercept: true);
            return;
        }

        var pendingSetupSummary = BuildPendingWorldSetupActionSummary(pendingSetupBeforeRaw);

        // Build incarnation action
        var parts = new List<string> { "Душа входит через Врата Души и воплощается в смертную жизнь." };

        if (!string.IsNullOrWhiteSpace(charDesc))
            parts.Add($"Персонаж: {charDesc}.");
        if (!string.IsNullOrWhiteSpace(worldDesc))
            parts.Add($"Мир: {worldDesc}.");
        if (!string.IsNullOrWhiteSpace(circumstances))
            parts.Add($"Обстоятельства начала: {circumstances}.");
        if (string.IsNullOrWhiteSpace(charDesc) && string.IsNullOrWhiteSpace(worldDesc))
        {
            parts.Add(string.IsNullOrWhiteSpace(pendingSetupSummary)
                ? "Хранитель выбирает мир и обстоятельства рождения для души."
                : $"Используй уже подготовленный pending world setup как главный входной контракт для мира и обстоятельств: {pendingSetupSummary}.");
        }
        else if (!string.IsNullOrWhiteSpace(pendingSetupSummary))
        {
            parts.Add($"Учитывай уже подготовленный pending world setup, не противоречь ему и не удаляй его смысл: {pendingSetupSummary}.");
        }

        var action =
            string.Join(" ", parts) +
            " В этом accepted turn не переключай душу локально в Mortal World и не создавай первый mortal bootstrap. " +
            "Сначала выполни только canonical TriggerIncarnation в game_state/control/incarnation_trigger.json, используя pending incarnation_world_setup как входной контракт. " +
            "После принятого TriggerIncarnation клиент сам выполнит локальный переход и запустит отдельный следующий ход для первого Mortal World bootstrap.";

        var pendingSetupAfterPreview = await BuildIncarnationPendingSetupAfterPreviewAsync(charDesc, worldDesc, circumstances);
        if (!ConfirmIncarnationContractPreview(charDesc, worldDesc, circumstances, action, pendingSetupBeforeRaw, pendingSetupAfterPreview))
            return;

        await _explorer.StagePendingLocalTurnRollbackSnapshotAsync(EnumerateIncarnationLocalPrepRollbackFiles());

        // Each accepted incarnation request must create a fresh mortal-world lore set.
        try
        {
            _fs.ClearCurrentWorldLore();
            await _worldDirectiveService.UpsertPendingSetupFromIncarnationPromptAsync(charDesc, worldDesc, circumstances);
            await _scenarioCoreService.RefreshFromPendingSetupAsync();
            _explorer.MarkExistingPendingLocalTurnValidationSnapshotFiles(
                WorldDirectiveService.PendingSetupPath,
                ScenarioCoreService.ManifestPath);
        }
        catch (Exception failure) when (failure is not CoordinatedStatePublicationUncertainException)
        {
            await _explorer.RestoreStagedLocalTurnRollbackSnapshotAsync();
            throw;
        }

        await ProcessPlayerTurn(action);
        });
    }

    private async Task<List<string>> CollectIncarnationBlockersAsync()
    {
        var blockers = new List<string>();

        var activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
            _fs,
            "resolve or repair_cancel the active afterlife spiritual conflict before Soul Gates");
        if (activeConflictBlocker != null)
            blockers.Add(activeConflictBlocker);

        var pendingConsultationState = await AfterlifeArchiveActionState.ReadConsultationStateAsync(_fs);
        if (pendingConsultationState.Exists)
        {
            blockers.Add(await BuildPendingFileBlockerAsync(
                AfterlifeArchiveActionState.ConsultationRequestPath,
                pendingConsultationState.IsMalformed ? "повреждённый запрос на архивную консультацию" : "незакрытый запрос на архивную консультацию",
                "archiveActionResolutions + soul_state.afterlifeArchive.actionReceipts[]"));
        }

        var pendingProjectFuelState = await AfterlifeArchiveActionState.ReadProjectFuelStateAsync(_fs);
        if (pendingProjectFuelState.Exists)
        {
            blockers.Add(await BuildPendingFileBlockerAsync(
                AfterlifeArchiveActionState.ProjectFuelRequestPath,
                pendingProjectFuelState.IsMalformed ? "повреждённый запрос на архивную подпитку проекта" : "незакрытый запрос на архивную подпитку проекта",
                "archiveActionResolutions + project/log effect only if request permits it"));
        }

        if (_fs.FileExists(GuardianAbodeOfferingState.PendingRequestPath))
        {
            blockers.Add(await GuardianAbodeOfferingState.ReadAsync(_fs) == null
                ? await BuildPendingFileBlockerAsync(GuardianAbodeOfferingState.PendingRequestPath, "повреждённое подношение Обители", "guardianPowerEvents.reasonType=offering; ink_feathers also require output/ink_feather_action_result.json")
                : await BuildPendingFileBlockerAsync(GuardianAbodeOfferingState.PendingRequestPath, "незакрытое подношение Обители", "guardianPowerEvents.reasonType=offering; ink_feathers also require output/ink_feather_action_result.json"));
        }

        var guardianTradeState = await GuardianTradeRequestState.ReadStateAsync(_fs);
        if (guardianTradeState.Exists)
        {
            blockers.Add(await BuildPendingFileBlockerAsync(
                GuardianTradeRequestState.PendingRequestPath,
                guardianTradeState.IsMalformed ? "повреждённый запрос на торговую витрину Хранителя" : "незакрытый запрос на торговую витрину Хранителя",
                "UpdateGuardians + guardian tradeInventory + tradeInventoryReceipts[]"));
        }

        var foundationState = await PlayerGuardianFoundationState.ReadStateAsync(_fs);
        if (foundationState.Exists)
        {
            blockers.Add(await BuildPendingFileBlockerAsync(
                PlayerGuardianFoundationState.PendingRequestPath,
                foundationState.IsMalformed ? "повреждённый ритуал основания собственного Хранителя" : "незакрытый ритуал основания собственного Хранителя",
                "UpdateGuardians.create + guardians/activeGuardian + playerGuardianFoundationHistory"));
        }

        var attractionState = await _systemGuardianLibraryService.ReadAttractionRequestDisplayStateAsync();
        if (attractionState.FilePresent)
        {
            blockers.Add(attractionState.IsMalformed
                ? await BuildPendingFileBlockerAsync(SystemGuardianLibraryService.AttractionRequestPath, "system_guardian_attraction.json повреждён: притяжение к извечному Хранителю", "UpdateGuardians + guardians/activeGuardian + chaosSeaNavigation или отмените attraction contract через client cancellation")
                : await BuildPendingFileBlockerAsync(SystemGuardianLibraryService.AttractionRequestPath, "незакрытое притяжение к извечному Хранителю", "UpdateGuardians + guardians/activeGuardian + chaosSeaNavigation или отмените attraction contract через client cancellation"));
        }

        if (_fs.FileExists(GuardianAbodeResidentRequestState.PendingResidentsRequestPath))
        {
            if (await GuardianAbodeResidentRequestState.IsResidentsRequestFileMalformedAsync(_fs))
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingResidentsRequestPath,
                    "повреждённый запрос на обновление состава Обители",
                    "UpdateGuardianAbodeResidents + roster receipts/history"));
            }
            else if ((await GuardianAbodeResidentRequestState.ReadResidentsRequestsAsync(_fs)).Count == 0)
            {
                GuardianAbodeResidentRequestState.ClearResidentsRequest(_fs);
            }
            else
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingResidentsRequestPath,
                    "незакрытый запрос на обновление состава Обители",
                    "UpdateGuardianAbodeResidents + roster receipts/history"));
            }
        }

        if (_fs.FileExists(GuardianAbodeResidentRequestState.PendingInteractionsRequestPath))
        {
            if (await GuardianAbodeResidentRequestState.IsInteractionRequestFileMalformedAsync(_fs))
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingInteractionsRequestPath,
                    "повреждённый запрос общения с резидентом Обители",
                    "residentInteractionLogUpdates + matching interaction receipts"));
            }
            else if ((await GuardianAbodeResidentRequestState.ReadInteractionRequestsAsync(_fs)).Count == 0)
            {
                GuardianAbodeResidentRequestState.ClearInteractionRequests(_fs);
            }
            else
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingInteractionsRequestPath,
                    "незакрытый запрос общения с резидентом Обители",
                    "residentInteractionLogUpdates + matching interaction receipts"));
            }
        }

        if (_fs.FileExists(GuardianAbodeResidentRequestState.PendingTransfersRequestPath))
        {
            if (await GuardianAbodeResidentRequestState.IsTransferRequestFileMalformedAsync(_fs))
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingTransfersRequestPath,
                    "повреждённый запрос перехода резидента между Обителями",
                    "UpdateGuardianAbodeResidentTransferReceipts + source/target resident state"));
            }
            else if ((await GuardianAbodeResidentRequestState.ReadTransferRequestsAsync(_fs)).Count == 0)
            {
                GuardianAbodeResidentRequestState.ClearTransferRequests(_fs);
            }
            else
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingTransfersRequestPath,
                    "незакрытый запрос перехода резидента между Обителями",
                    "UpdateGuardianAbodeResidentTransferReceipts + source/target resident state"));
            }
        }

        if (_fs.FileExists(GuardianAbodeResidentRequestState.PendingManifestationRequestPath))
        {
            if (await GuardianAbodeResidentRequestState.IsManifestationRequestFileMalformedAsync(_fs))
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    GuardianAbodeResidentRequestState.PendingManifestationRequestPath,
                    "повреждённый mortal-only запрос проявления companion-резидента",
                    "repair pending_resident_companion_manifestation_request.json before Soul Gates"));
            }
            else
            {
                var manifestationRequests = await GuardianAbodeResidentRequestState.ReadManifestationRequestsAsync(_fs);
                if (manifestationRequests.Count == 0)
                    GuardianAbodeResidentRequestState.ClearManifestationRequest(_fs);
            }
        }

        var npcSocialState = await ActorSocialInteractionRequestState.ReadNpcRequestsStateAsync(_fs);
        if (npcSocialState.FilePresent)
        {
            if (npcSocialState.IsMalformed)
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    ActorSocialInteractionRequestState.PendingNpcRequestPath,
                    "повреждённый mortal-only NPC social request",
                    "repair pending_npc_social_interactions.json before Soul Gates"));
            }
            else if (npcSocialState.Requests.Count == 0)
            {
                ActorSocialInteractionRequestState.ClearNpcRequests(_fs);
            }
            else
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    ActorSocialInteractionRequestState.PendingNpcRequestPath,
                    "незакрытый mortal-only NPC social request",
                    "close through npcInteractionJournalUpdates in Mortal World or repair before Soul Gates"));
            }
        }

        var npcTradeState = await ClassifyRequestsPendingFileAsync(NpcTradeRequestState.PendingRequestPath);
        if (npcTradeState == RequestsPendingFileState.ActiveOrMalformed)
        {
            blockers.Add(await BuildPendingFileBlockerAsync(
                NpcTradeRequestState.PendingRequestPath,
                "незакрытый или повреждённый mortal-only NPC trade request",
                "close through UpdateNpcTradeInventoryReceipts in Mortal World or repair before Soul Gates"));
        }
        else if (npcTradeState == RequestsPendingFileState.ValidEmpty)
        {
            _fs.DeleteFile(NpcTradeRequestState.PendingRequestPath);
        }

        var guardianSocialState = await ActorSocialInteractionRequestState.ReadGuardianRequestsStateAsync(_fs);
        if (guardianSocialState.FilePresent)
        {
            if (guardianSocialState.IsMalformed)
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    ActorSocialInteractionRequestState.PendingGuardianRequestPath,
                    "повреждённый социальный запрос к Хранителю",
                    "guardianSocialJournalUpdates with matching requestId/guardianId/interactionType"));
            }
            else if (guardianSocialState.Requests.Count == 0)
            {
                ActorSocialInteractionRequestState.ClearGuardianRequests(_fs);
            }
            else
            {
                blockers.Add(await BuildPendingFileBlockerAsync(
                    ActorSocialInteractionRequestState.PendingGuardianRequestPath,
                    "незакрытый социальный запрос к Хранителю",
                    "guardianSocialJournalUpdates with matching requestId/guardianId/interactionType"));
            }
        }

        foreach (var shiningPending in await GetBlockingShiningPendingContractPathsAsync())
            blockers.Add(shiningPending);

        var shiningJson = await _fs.ReadFileAsync(ShiningAbodeState.StatePath);
        if (!string.IsNullOrWhiteSpace(shiningJson))
        {
            try
            {
                if (JsonNode.Parse(shiningJson) is JsonObject shiningRoot &&
                    shiningRoot["pendingNativeFactionDiscovery"] is not null)
                {
                    blockers.Add($"{ShiningAbodeState.StatePath}.pendingNativeFactionDiscovery: legacy Shining discovery contract не закрыт\n  закрытие: discover_native_faction legacy receipt + pendingNativeFactionDiscovery=null before Soul Gates");
                }
            }
            catch
            {
                blockers.Add($"{ShiningAbodeState.StatePath}: повреждённый Shining owner state; repair before Soul Gates");
            }
        }

        return blockers;
    }

    private async Task<SystemGuardianLibraryService.SystemGuardianPresetDescriptor?> PromptSystemGuardianPresetSelectionAsync()
    {
        var presets = await _systemGuardianLibraryService.GetAvailablePresetsAsync(includeDossier: true);
        var userDir = _systemGuardianLibraryService.GetUserDirectoryPath();

        if (presets.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]⚠ В библиотеке извечных хранителей пока нет ни одного пресета.[/]");
            AnsiConsole.MarkupLine($"[dim]Добавьте свои папки в: {Markup.Escape(userDir)}[/]");
            AnsiConsole.MarkupLine($"[grey]{_loc.T("press_any_key")}[/]");
            _inputSource.ReadKey(intercept: true);
            return null;
        }

        while (true)
        {
            var presetIndex = PromptGuardianPresetChoice(presets, userDir);

            if (presetIndex == -1)
                return null;

            if (presetIndex == -2)
            {
                OpenFolderOrPrintPath(userDir, _inputSource);
                continue;
            }

            if (presetIndex < 0 || presetIndex >= presets.Count)
                continue;

            var preset = presets[presetIndex];
            if (ConfirmSystemGuardianPresetSelection(preset))
                return preset;
        }
    }

    private bool ConfirmSystemGuardianPresetSelection(SystemGuardianLibraryService.SystemGuardianPresetDescriptor preset)
    {
        var dossier = preset.DossierMarkdown?.Trim() ?? "";
        var dossierLines = dossier
            .Replace("\r\n", "\n")
            .Split('\n')
            .ToList();

        var lines = new List<string>
        {
            $"[bold cyan]{Markup.Escape(preset.DisplayName)}[/]",
            "",
            $"[white]Домен:[/] {Markup.Escape(preset.Domain)}",
            $"[white]Архетип:[/] {Markup.Escape(preset.Archetype)}",
            $"[white]Тон:[/] {Markup.Escape(preset.Tone)}",
            $"[white]Обитель:[/] {Markup.Escape(preset.AbodeName)}",
            $"[white]Сводка:[/] {Markup.Escape(preset.Summary)}"
        };

        if (preset.CoreValues.Count > 0)
            lines.Add($"[white]Ценности:[/] {Markup.Escape(string.Join(", ", preset.CoreValues))}");

        if (dossierLines.Count > 0)
        {
            lines.Add("");
            lines.Add("[bold]Досье:[/]");
            lines.AddRange(dossierLines.Select(line => Markup.Escape(line)));
        }

        AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", lines)))
        {
            Header = new PanelHeader(" 🛡️ Системный хранитель ", Justify.Center),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.Cyan1),
            Padding = new Padding(1, 1),
            Expand = true
        });

        WriteMainMenuJsonAuditPanel("Полный JSON system guardian preset", BuildSystemGuardianPresetAuditNode(preset), Color.Cyan1);

        return ConfirmWithConsoleObservation(
            "[yellow]Выбрать этого хранителя для новой игры?[/]",
            "Выбрать этого хранителя для новой игры?",
            defaultValue: true,
            slug: "new-game-guardian-confirmation",
            title: "Выбор хранителя");
    }

    private async Task<JsonNode?> BuildIncarnationPendingSetupAfterPreviewAsync(string characterDescription, string worldDescription, string circumstances)
    {
        var pending = await _worldDirectiveService.ReadPendingSetupAsync();
        if (pending == null &&
            string.IsNullOrWhiteSpace(characterDescription) &&
            string.IsNullOrWhiteSpace(worldDescription) &&
            string.IsNullOrWhiteSpace(circumstances))
        {
            return null;
        }

        pending ??= new WorldDirectiveService.PendingWorldSetup
        {
            Mode = "manual",
            WorldDirectives = new WorldDirectiveService.WorldDirectives()
        };

        if (!string.IsNullOrWhiteSpace(characterDescription))
            pending.CharacterDescription = characterDescription.Trim();
        if (!string.IsNullOrWhiteSpace(circumstances))
            pending.StartingCircumstances = circumstances.Trim();
        if (string.IsNullOrWhiteSpace(pending.WorldDirectives.SettingSummary) &&
            !string.IsNullOrWhiteSpace(worldDescription))
            pending.WorldDirectives.SettingSummary = worldDescription.Trim();
        if (string.IsNullOrWhiteSpace(pending.WorldDirectives.DetailedWorldDescription) &&
            !string.IsNullOrWhiteSpace(worldDescription))
            pending.WorldDirectives.DetailedWorldDescription = worldDescription.Trim();
        if (!string.IsNullOrWhiteSpace(circumstances))
        {
            var note = $"Стартовые обстоятельства: {circumstances.Trim()}";
            if (!pending.WorldDirectives.ContinuityNotes.Contains(note, StringComparer.OrdinalIgnoreCase))
                pending.WorldDirectives.ContinuityNotes.Add(note);
        }
        if (pending.Mode == "profile")
            pending.Mode = "mixed";

        return JsonSerializer.SerializeToNode(pending, JsonOpts);
    }

    private static string BuildPendingWorldSetupActionSummary(string? pendingSetupRaw)
    {
        if (string.IsNullOrWhiteSpace(pendingSetupRaw))
            return string.Empty;

        try
        {
            if (JsonNode.Parse(pendingSetupRaw) is not JsonObject root)
                return "pending setup exists but is not a JSON object";

            var parts = new List<string>();
            AddPendingSetupSummaryPart(parts, "sourceId", root["sourceId"]);
            AddPendingSetupSummaryPart(parts, "mode", root["mode"]);
            AddPendingSetupSummaryPart(parts, "character", root["characterDescription"]);
            AddPendingSetupSummaryPart(parts, "circumstances", root["startingCircumstances"]);

            if (root["worldDirectives"] is JsonObject worldDirectives)
            {
                AddPendingSetupSummaryPart(parts, "setting", worldDirectives["settingSummary"]);
                AddPendingSetupSummaryPart(parts, "genre", worldDirectives["genre"]);
                AddPendingSetupSummaryPart(parts, "tone", worldDirectives["tone"]);
                AddPendingSetupSummaryPart(parts, "detailedWorldDescription", worldDirectives["detailedWorldDescription"]);
            }

            return parts.Count == 0
                ? $"pending setup exists; inspect {WorldDirectiveService.PendingSetupPath}"
                : string.Join("; ", parts);
        }
        catch
        {
            return "pending setup exists but is malformed; preserve it for repair instead of contradicting it";
        }
    }

    private static bool TryDescribeMalformedPendingWorldSetup(string? pendingSetupRaw, out string description)
    {
        description = string.Empty;
        if (string.IsNullOrWhiteSpace(pendingSetupRaw))
            return false;

        try
        {
            if (JsonNode.Parse(pendingSetupRaw) is not JsonObject root)
            {
                description = "root должен быть JSON object";
                return true;
            }

            if (root.TryGetPropertyValue("worldDirectives", out var worldDirectivesNode) &&
                worldDirectivesNode is not JsonObject)
            {
                description = "worldDirectives должен быть non-null JSON object";
                return true;
            }

            var setup = JsonSerializer.Deserialize<WorldDirectiveService.PendingWorldSetup>(pendingSetupRaw, JsonOpts);
            if (setup == null)
            {
                description = "не удалось прочитать PendingWorldSetup";
                return true;
            }

            if (setup.WorldDirectives == null)
            {
                description = "worldDirectives должен быть non-null JSON object";
                return true;
            }

            description = string.Empty;
            return false;
        }
        catch (Exception ex)
        {
            description = $"JSON unreadable: {ex.GetType().Name}";
            return true;
        }
    }

    private string[] EnumerateIncarnationLocalPrepRollbackFiles()
    {
        string[] fixedPaths = [
            WorldDirectiveService.PendingSetupPath,
            ScenarioCoreService.ManifestPath
        ];
        var lease = _fs.AcquireCanonicalWriteLeaseAsync().GetAwaiter().GetResult();
        Exception? publicationUncertainty = null;
        try
        {
            // Scan raw names for full fixed-path aliases, including ancestor casing.
            // The rest of the session inventory is not part of this capture cohort.
            var rawFiles = _fs.EnumerateCanonicalLocalTreeFiles(lease, "lore/current_world")
                .Concat(_fs.EnumerateFiles(lease, "*").Where(path =>
                    fixedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
                .Concat(fixedPaths).ToArray();
            PendingTurnSnapshotAuthority.RequireExactSignedPaths(rawFiles);
            return rawFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (CoordinatedStatePublicationUncertainException failure)
        {
            publicationUncertainty = failure;
            throw;
        }
        finally
        {
            CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(
                _fs, lease, completed: false, operationFailure: publicationUncertainty)
                .GetAwaiter().GetResult();
        }
    }

    private static void AddPendingSetupSummaryPart(List<string> parts, string label, JsonNode? node)
    {
        var value = GetNodeString(node);
        if (string.IsNullOrWhiteSpace(value))
            return;

        const int maxLength = 220;
        value = value.Length > maxLength ? value[..maxLength] + "..." : value;
        parts.Add($"{label}={value}");
    }

    private bool ConfirmIncarnationContractPreview(
        string characterDescription,
        string worldDescription,
        string circumstances,
        string playerAction,
        string? pendingSetupBeforeRaw,
        JsonNode? pendingSetupAfterPreview)
    {
        var setupState = string.IsNullOrWhiteSpace(pendingSetupBeforeRaw)
            ? "Отдельной настройки мира ещё нет."
            : "Существующая настройка следующего мира будет учтена.";
        var setupAfter = pendingSetupAfterPreview == null
            ? "Новая настройка мира не будет создана из пустого описания."
            : "Настройка следующего мира будет сохранена для Хранителя перед отправкой.";

        var lines = new List<string>
        {
            "[bold yellow]⚔️ Предпросмотр воплощения через Врата Души[/]",
            "",
            "Вы просите Хранителя открыть путь в новую смертную жизнь. Игра отправит ему описание будущего персонажа, мира и обстоятельств старта.",
            "",
            "[bold]Что увидит Хранитель:[/]",
            $"  • Душа и роль: {Markup.Escape(ShortPlayerFacingPreview(characterDescription))}",
            $"  • Мир: {Markup.Escape(ShortPlayerFacingPreview(worldDescription))}",
            $"  • Первые обстоятельства: {Markup.Escape(ShortPlayerFacingPreview(circumstances))}",
            "",
            "[bold]Настройка мира:[/]",
            $"  • {Markup.Escape(setupState)}",
            $"  • {Markup.Escape(setupAfter)}",
            "",
            "[bold]Что произойдёт после подтверждения:[/]",
            "  • Хранитель подготовит Врата Души и точку входа в будущую жизнь.",
            "  • До принятого ответа вы остаётесь в Море Хаоса.",
            "  • После принятого ответа клиент сам начнёт первый ход смертного мира.",
            "",
            "[dim]Технические детали контракта скрыты: если Хранитель не сможет подготовить воплощение, игра вернёт вас к безопасному состоянию и попросит повторить или исправить запрос.[/]"
        };

        AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", lines)))
        {
            Header = new PanelHeader(" ⚔️ Воплощение через Врата Души ", Justify.Center),
            Border = BoxBorder.Double,
            BorderStyle = new Style(Color.Yellow),
            Padding = new Padding(2, 1),
            Expand = true
        });

        return ConfirmWithConsoleObservation(
            "[yellow]Отправить запрос Хранителю?[/]",
            "Отправить запрос Хранителю?",
            defaultValue: true,
            slug: "incarnation-contract-confirmation",
            title: "Воплощение через Врата Души");
    }

    private static string ShortPlayerFacingPreview(string value)
    {
        value = string.IsNullOrWhiteSpace(value) ? "не указано; Хранитель выберет сам" : value.Trim();
        value = value.Replace('\r', ' ').Replace('\n', ' ');

        const int maxLength = 240;
        return value.Length <= maxLength ? value : value[..maxLength] + "...";
    }

    private async Task<string> BuildPendingFileBlockerAsync(string path, string title, string closure)
    {
        var raw = await _fs.ReadFileAsync(path);
        var identity = DescribePendingFileIdentity(raw);
        return $"{path}: {title}\n  identity: {identity}\n  закрытие: {closure}\n{DescribePendingFilePayload(raw)}";
    }

    private static string BuildArchiveConsultationBlocker(AfterlifeArchiveActionState.PendingArchiveConsultationRequest? request) =>
        request == null
            ? $"{AfterlifeArchiveActionState.ConsultationRequestPath}: unreadable; закрытие: archiveActionResolutions + soul_state.afterlifeArchive.actionReceipts[]."
            : $"{AfterlifeArchiveActionState.ConsultationRequestPath}: requestId={request.RequestId}, archiveId={request.ArchiveId}, requestedMode={request.RequestedMode}; закрытие: archiveActionResolutions + soul_state.afterlifeArchive.actionReceipts[].";

    private static string BuildArchiveProjectFuelBlocker(AfterlifeArchiveActionState.PendingArchiveProjectFuelRequest? request) =>
        request == null
            ? $"{AfterlifeArchiveActionState.ProjectFuelRequestPath}: unreadable; закрытие: archiveActionResolutions + allowed project/log effect."
            : $"{AfterlifeArchiveActionState.ProjectFuelRequestPath}: requestId={request.RequestId}, archiveId={request.ArchiveId}, targetProjectId={request.TargetProjectId}, requestedMode={request.RequestedMode}; закрытие: archiveActionResolutions + allowed project/log effect.";

    private static string BuildGuardianTradeBlocker(GuardianTradeRequestState.PendingGuardianTradeRequest? request) =>
        request == null
            ? $"{GuardianTradeRequestState.PendingRequestPath}: unreadable; закрытие: UpdateGuardians + guardian tradeInventory + tradeInventoryReceipts[]."
            : $"{GuardianTradeRequestState.PendingRequestPath}: requestId={request.RequestId}, guardianId={request.GuardianId}, returnCycleId={request.ReturnCycleId}, derivedTradeSlotCount={request.DerivedTradeSlotCount}; закрытие: UpdateGuardians + guardian tradeInventory + tradeInventoryReceipts[].";

    private static string BuildFoundationBlocker(PlayerGuardianFoundationState.PendingPlayerGuardianFoundationRequest? request) =>
        request == null
            ? $"{PlayerGuardianFoundationState.PendingRequestPath}: unreadable; закрытие: UpdateGuardians.create + guardians/activeGuardian + playerGuardianFoundationHistory."
            : $"{PlayerGuardianFoundationState.PendingRequestPath}: requestId={request.RequestId}, proposedDisplayName={request.ProposedDisplayName}, previousGuardianId={request.PreviousGuardianId}; закрытие: UpdateGuardians.create + guardians/activeGuardian + playerGuardianFoundationHistory.";

    private static string DescribePendingFileIdentity(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "identity unavailable: file is empty or unreadable";

        try
        {
            var node = JsonNode.Parse(raw);
            var root = node as JsonObject;
            if (root == null)
                return "identity unavailable: root is not an object";

            var payloads = root["requests"] is JsonArray requests
                ? requests.OfType<JsonObject>().ToList()
                : new List<JsonObject> { root };
            if (payloads.Count == 0)
                payloads.Add(root);

            var summaries = new List<string>();
            for (var i = 0; i < payloads.Count; i++)
            {
                var source = payloads[i];
                var parts = new[]
                {
                    ("requestId", GetAuditNodeString(source["requestId"])),
                    ("actionType", GetAuditNodeString(source["actionType"])),
                    ("interactionType", GetAuditNodeString(source["interactionType"])),
                    ("requestedMode", GetAuditNodeString(source["requestedMode"])),
                    ("requestMode", GetAuditNodeString(source["requestMode"])),
                    ("offeringType", GetAuditNodeString(source["offeringType"])),
                    ("guardianId", GetAuditNodeString(source["guardianId"])),
                    ("abodeId", GetAuditNodeString(source["abodeId"])),
                    ("residentId", GetAuditNodeString(source["residentId"])),
                    ("sourceGuardianId", GetAuditNodeString(source["sourceGuardianId"])),
                    ("sourceAbodeId", GetAuditNodeString(source["sourceAbodeId"])),
                    ("targetGuardianId", GetAuditNodeString(source["targetGuardianId"])),
                    ("targetAbodeId", GetAuditNodeString(source["targetAbodeId"])),
                    ("targetProjectId", GetAuditNodeString(source["targetProjectId"])),
                    ("factionId", GetAuditNodeString(source["factionId"])),
                    ("projectId", GetAuditNodeString(source["projectId"])),
                    ("relicId", GetAuditNodeString(source["relicId"])),
                    ("archiveId", GetAuditNodeString(source["archiveId"])),
                    ("tradeCycleId", GetAuditNodeString(source["tradeCycleId"])),
                    ("returnCycleId", GetAuditNodeString(source["returnCycleId"])),
                    ("createdAtTurn", GetAuditNodeString(source["createdAtTurn"])),
                    ("costFeathers", GetAuditNodeString(source["costFeathers"])),
                    ("costLightSparks", GetAuditNodeString(source["costLightSparks"])),
                    ("quotedCostFeathers", GetAuditNodeString(source["quotedCostFeathers"])),
                    ("quotedCostLightSparks", GetAuditNodeString(source["quotedCostLightSparks"])),
                    ("inkFeathersOffered", GetAuditNodeString(source["inkFeathersOffered"])),
                    ("derivedTradeSlotCount", GetAuditNodeString(source["derivedTradeSlotCount"])),
                    ("derivedRarityCeiling", GetAuditNodeString(source["derivedRarityCeiling"]))
                }
                .Where(part => !string.IsNullOrWhiteSpace(part.Item2))
                .Select(part => $"{part.Item1}={part.Item2}")
                .ToArray();

                summaries.Add(parts.Length == 0
                    ? $"request[{i}]: identity fields not found; inspect full pending JSON"
                    : $"request[{i}]: {string.Join(", ", parts)}");
            }

            return string.Join("; ", summaries);
        }
        catch (Exception ex)
        {
            return $"identity unavailable: malformed JSON ({ex.GetType().Name})";
        }
    }

    private static string DescribePendingFilePayload(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "  full payload: <empty>";

        try
        {
            var node = JsonNode.Parse(raw);
            if (node == null)
                return "  full payload: <unreadable>";

            var payloadLines = node.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)
                .Split('\n')
                .Select(line => $"    {line.TrimEnd('\r')}");
            return "  full payload:\n" + string.Join("\n", payloadLines);
        }
        catch (Exception ex)
        {
            return $"  full payload: malformed JSON ({ex.GetType().Name})";
        }
    }

    private static string? GetAuditNodeString(JsonNode? node)
    {
        if (node == null)
            return null;

        if (node is JsonArray array)
        {
            var values = array
                .Select(GetAuditNodeString)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Take(8)
                .ToArray();
            return values.Length == 0 ? null : $"[{string.Join(", ", values)}]";
        }

        if (node is JsonObject)
            return null;

        try
        {
            return node.GetValue<string>();
        }
        catch
        {
            return node.ToJsonString().Trim('"');
        }
    }

    private static JsonObject BuildSystemGuardianPresetAuditNode(SystemGuardianLibraryService.SystemGuardianPresetDescriptor preset) =>
        new()
        {
            ["presetId"] = preset.PresetId,
            ["displayName"] = preset.DisplayName,
            ["summary"] = preset.Summary,
            ["libraryKind"] = preset.LibraryKind,
            ["version"] = preset.Version,
            ["domain"] = preset.Domain,
            ["archetype"] = preset.Archetype,
            ["tone"] = preset.Tone,
            ["coreValues"] = new JsonArray(preset.CoreValues.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
            ["defaultNameVariant"] = preset.DefaultNameVariant,
            ["feminineNameVariant"] = preset.FeminineNameVariant,
            ["masculineNameVariant"] = preset.MasculineNameVariant,
            ["neutralNameVariant"] = preset.NeutralNameVariant,
            ["formFlexibility"] = preset.FormFlexibility,
            ["defaultPresentationStyle"] = preset.DefaultPresentationStyle,
            ["defaultPronouns"] = preset.DefaultPronouns,
            ["defaultAppearanceDescription"] = preset.DefaultAppearanceDescription,
            ["abodeName"] = preset.AbodeName,
            ["abodeTheme"] = preset.AbodeTheme,
            ["mustPreserve"] = new JsonArray(preset.MustPreserve.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
            ["canVary"] = new JsonArray(preset.CanVary.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
            ["forbidden"] = new JsonArray(preset.Forbidden.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
            ["searchLabel"] = preset.SearchLabel,
            ["searchKeywords"] = new JsonArray(preset.SearchKeywords.Select(value => JsonValue.Create(value)).ToArray<JsonNode?>()),
            ["directoryName"] = preset.DirectoryName,
            ["directoryPath"] = preset.DirectoryPath,
            ["manifestPath"] = preset.ManifestPath,
            ["dossierPath"] = preset.DossierPath,
            ["dossierMarkdown"] = preset.DossierMarkdown,
            ["promptPackage"] = preset.PromptPackage
        };

    private static void WriteMainMenuJsonAuditPanel(string title, JsonNode node, Color borderColor)
    {
        var json = node.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed);
        AnsiConsole.Write(new Panel(new Text(json))
        {
            Header = new PanelHeader($" {Markup.Escape(title)} ", Justify.Center),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(borderColor),
            Padding = new Padding(1, 1),
            Expand = true
        });
    }

    private void OpenFolderOrPrintPath(string directoryPath, IConsoleInputSource inputSource)
    {
        var result = _desktopPathOpener.OpenFolder(directoryPath);
        AnsiConsole.MarkupLine(result.ToMarkup());
        if (result.Status != DesktopOpenStatus.Requested) inputSource.ReadKey(intercept: true);
    }

    /// <summary>
    /// Handles the voluntary end of mortal life — returns the soul to the Chaos Sea.
    /// Collects a brief life summary for Guardian knowledge persistence.
    /// </summary>
    private async Task HandleEndOfLife()
    {
        var confirm = ConfirmWithConsoleObservation(
            "[yellow]Вы уверены, что хотите завершить смертную жизнь?[/]",
            "Вы уверены, что хотите завершить смертную жизнь?",
            defaultValue: false,
            slug: "end-of-life-confirmation",
            title: "Завершить смертную жизнь");
        if (!confirm)
            return;

        // Ask for brief life summary (Guardian knowledge persistence)
        AnsiConsole.Write(new Rule("[gold1]📜 Итоги смертной жизни[/]").RuleStyle("gold1"));
        AnsiConsole.MarkupLine("[dim]Опишите кратко, чем запомнилась эта жизнь (или оставьте пустым):[/]");
        RecordConsoleObservation(
            ConsoleE2EInputMode.TextPrompt,
            "Итоги смертной жизни",
            "Итоги смертной жизни\nОпишите кратко, чем запомнилась эта жизнь (или оставьте пустым):\nИтог:",
            [],
            selectedOption: null,
            slug: "end-of-life-summary");
        var lifeSummary = PromptTextInput("[cyan]Итог:[/]", allowEmpty: true, preserveNewlines: true);

        var autoSummary = BuildLifeSummary(lifeSummary);
        var action =
            "Я осознанно завершаю эту смертную жизнь. " +
            "В этом accepted turn НЕ проводи Оценку Жизни и НЕ переводи душу локально в итог afterlife narration. " +
            "Сначала выполни только canonical lifecycle trigger: запиши game_state/control/life_transitions.json с reason='Voluntary' и кратким summary завершённой жизни. " +
            "После принятого TriggerLifeEnd клиент сам запустит отдельный следующий ход для Оценки Жизни. " +
            $"Краткий итог жизни: {autoSummary}";
        await ProcessPlayerTurn(action);
    }

    private async Task HandleReenterShiningAbode()
    {
        if (!_stateManager.CurrentState.IsInChaosSea)
            return;

        var previousShiningJson = await _fs.ReadFileAsync(ShiningAbodeState.StatePath);
        var shiningRoot = await TryReadShiningAbodeStateRootAsync();
        if (shiningRoot == null)
            return;

        var rawOwnerStateIssue = ShiningAbodeState.ValidateRawOwnerStateForActionableMode(shiningRoot);
        if (!string.IsNullOrWhiteSpace(rawOwnerStateIssue))
        {
            AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители повреждено; локальный возврат заблокирован fail-closed до repair.[/]");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(rawOwnerStateIssue)}[/]");
            return;
        }

        if (!string.Equals(GetNodeString(shiningRoot["availability"]), "active", StringComparison.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine("[yellow]Сияющая Обитель сейчас недоступна для возврата.[/]");
            return;
        }

        if (shiningRoot["preparedIncarnationPackage"] != null)
        {
            AnsiConsole.MarkupLine("[yellow]Возврат в Сияющую Обитель невозможен, пока ожидается bootstrap следующей жизни.[/]");
            return;
        }

        var rawReturnGuard = await _fs.ReadFileAsync(AfterlifeReturnGuardService.GuardPath);
        var guardSemanticState = AfterlifeReturnGuardService.Classify(rawReturnGuard, out var returnGuard);
        if (guardSemanticState == AfterlifeReturnGuardSemanticState.BlockingInvalid)
        {
            AnsiConsole.MarkupLine("[yellow]Возврат в Сияющую Обитель заблокирован, пока клиент не очистит повреждённый или семантически невалидный post-life guard.[/]");
            return;
        }

        if (guardSemanticState == AfterlifeReturnGuardSemanticState.ActiveValid && returnGuard != null)
        {
            AnsiConsole.MarkupLine("[yellow]Сначала должен пройти хотя бы один обычный ход в Море Хаоса после Оценки Жизни.[/]");
            return;
        }

        var activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
            _fs,
            "закройте активный духовный конфликт через mode=resolve или mode=repair_cancel перед reenter_shining_abode");
        if (activeConflictBlocker != null)
        {
            AnsiConsole.MarkupLine("[yellow]Возврат в Сияющую Обитель заблокирован активным духовным конфликтом.[/]");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(activeConflictBlocker)}[/]");
            return;
        }

        var localResourceTurn = Math.Max(1, _gameLoop.TurnNumber + 1);
        JsonObject normalizedRoot;
        JsonObject projectedSoulRoot;
        ShiningReturnCycleResourceFilePlan returnCyclePlan;
        {
        await using var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        previousShiningJson = await _fs.ReadFileAsync(
            writeLease,
            ShiningAbodeState.StatePath);
        if (string.IsNullOrWhiteSpace(previousShiningJson))
            return;
        try
        {
            shiningRoot = JsonNode.Parse(previousShiningJson) as JsonObject
                ?? throw new InvalidOperationException("shining_abode_state.json должен быть object root.");
        }
        catch
        {
            AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители изменилось или повреждено перед построением return-cycle.[/]");
            return;
        }
        rawOwnerStateIssue = ShiningAbodeState.ValidateRawOwnerStateForActionableMode(shiningRoot);
        if (!string.IsNullOrWhiteSpace(rawOwnerStateIssue) ||
            !string.Equals(GetNodeString(shiningRoot["availability"]), "active", StringComparison.OrdinalIgnoreCase) ||
            shiningRoot["preparedIncarnationPackage"] != null)
        {
            AnsiConsole.MarkupLine("[yellow]Состояние Сияющей Обители изменилось перед построением return-cycle. Возврат отменён fail-closed.[/]");
            return;
        }

        rawReturnGuard = await _fs.ReadFileAsync(
            writeLease,
            AfterlifeReturnGuardService.GuardPath);
        guardSemanticState = AfterlifeReturnGuardService.Classify(
            rawReturnGuard,
            out returnGuard);
        activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
            _fs,
            "закройте активный духовный конфликт через mode=resolve или mode=repair_cancel перед reenter_shining_abode");
        if (guardSemanticState != AfterlifeReturnGuardSemanticState.Absent ||
            activeConflictBlocker != null)
        {
            AnsiConsole.MarkupLine("[yellow]Return guard или духовный конфликт изменился перед построением return-cycle. Возврат отменён.[/]");
            return;
        }

        var residentJson = await _fs.ReadFileAsync(
            writeLease,
            GuardianAbodeResidentState.StatePath);
        JsonObject? residentRoot = null;
        if (!string.IsNullOrWhiteSpace(residentJson))
        {
            try
            {
                residentRoot = JsonNode.Parse(residentJson) as JsonObject;
            }
            catch
            {
                residentRoot = null;
            }
        }

        JsonObject? guardiansRoot = null;
        var guardiansJson = await _fs.ReadFileAsync(
            writeLease,
            "game_state/meta/guardians.json");
        if (!string.IsNullOrWhiteSpace(guardiansJson))
        {
            try
            {
                guardiansRoot = JsonNode.Parse(guardiansJson) as JsonObject;
            }
            catch
            {
                guardiansRoot = null;
            }
        }

        normalizedRoot = ShiningAbodeState.ReenterOrdinaryActiveState(
            shiningRoot,
            residentRoot,
            guardiansRoot);
        var previousSoulJson = await _fs.ReadFileAsync(
            writeLease,
            "game_state/meta/soul_state.json");
        if (string.IsNullOrWhiteSpace(previousSoulJson))
        {
            AnsiConsole.MarkupLine("[red]Не удалось подтвердить текущий realm души. Возврат в Сияющую Обитель отменён.[/]");
            return;
        }

        JsonObject soulRoot;
        try
        {
            soulRoot = JsonNode.Parse(previousSoulJson) as JsonObject
                ?? throw new InvalidOperationException("soul_state.json должен быть object root.");
        }
        catch
        {
            AnsiConsole.MarkupLine("[red]soul_state.json повреждён и не позволяет безопасно вернуть душу в Сияющую Обитель.[/]");
            return;
        }

        projectedSoulRoot = soulRoot.DeepClone() as JsonObject ?? new JsonObject();
        projectedSoulRoot["currentRealm"] = "Shining Abode";
        returnCyclePlan = await ShiningReturnCycleResourceService.BuildAsync(
            _fs,
            writeLease,
            normalizedRoot,
            projectedSoulRoot,
            ShiningReturnCycleTransitionKind.OrdinaryReentryFromChaosSea,
            localResourceTurn);
        }
        if (!returnCyclePlan.IsValid)
        {
            var issueSummary = string.Join(
                "; ",
                returnCyclePlan.Issues.Select(issue =>
                    $"{issue.Code ?? "shining_return_cycle_invalid"}: {issue.Actual ?? issue.Message}"));
            AnsiConsole.MarkupLine(
                "[red]Не удалось построить единый resource-plan нового сияющего return-cycle. Возврат отменён без записи.[/]");
            if (!string.IsNullOrWhiteSpace(issueSummary))
                AnsiConsole.MarkupLine($"[dim]{Markup.Escape(issueSummary)}[/]");
            return;
        }
        var reentrySideEffects = await BuildShiningReentrySideEffectPreviewAsync(
            returnCyclePlan,
            localResourceTurn);
        var autoTradeCreatesPending = reentrySideEffects.AutoTradeRefresh.CreatedRequestCount > 0;
        var autoTradeChangesPendingFile = reentrySideEffects.AutoTradeRefresh.StateChanged;
        var autoTradeCleanupOnly = autoTradeChangesPendingFile && !autoTradeCreatesPending;
        var affectedFiles = new JsonArray(
            JsonValue.Create(ShiningAbodeState.StatePath),
            JsonValue.Create("game_state/meta/soul_state.json"),
            JsonValue.Create(ResourceMaterializationContract.StatePath),
            JsonValue.Create(ResourceMaterializationContract.HistoryPath));
        if (autoTradeChangesPendingFile)
            affectedFiles.Add(ShiningTradeRequestState.PendingRequestsPath);

        var reenterPreviewLines = new List<string>
        {
            "[bold yellow]Возврат в активную Сияющую Обитель[/]",
            "",
            "[bold]Тип изменения:[/] client-local coordinated write; GM turn не отправляется.",
            "[bold]Это НЕ Ascension, НЕ New Game+ и НЕ новое воплощение.[/]",
            "[bold]Affected files:[/]",
            $"  • {ShiningAbodeState.StatePath} [dim](ordinary active state normalization)[/]",
            "  • game_state/meta/soul_state.json [dim](currentRealm: Chaos Sea -> Shining Abode)[/]",
            "",
            "[bold]Блокеры уже проверены:[/]",
            "  • shining_abode_state.availability == active",
            "  • preparedIncarnationPackage отсутствует",
            $"  • {AfterlifeReturnGuardService.GuardPath} не содержит активный post-life guard",
            "",
            "[bold]Return-cycle sync:[/]",
            $"  • currentReturnCycleId: {Markup.Escape(reentrySideEffects.BeforeReturnCycleId)} -> {Markup.Escape(reentrySideEffects.AfterReturnCycleId)}",
            $"  • common gacha_attempts: {reentrySideEffects.GachaAttemptsCurrent} / {reentrySideEffects.GachaAttemptsMaximum}",
            $"  • scope rotation: {(reentrySideEffects.ScopeRotated ? "yes" : "no")}; old scope retires through the common immutable history",
            $"  • auto trade refresh: {ShiningTradeRequestState.PendingRequestsPath}; tradeCycleId={Markup.Escape(reentrySideEffects.AutoTradeRefresh.TradeCycleId)}; createdRequests={reentrySideEffects.AutoTradeRefresh.CreatedRequestCount}; pendingFileWouldChange={(autoTradeChangesPendingFile ? "yes" : "no")}",
            "",
            autoTradeCreatesPending
                ? "[bold]Последствия подтверждения:[/] вы возвращаетесь в уже существующую Обитель; ход GM не отправляется, но client-owned auto refresh создаст/обновит pending Shining trade contract для следующего GM closure."
                : autoTradeCleanupOnly
                    ? "[bold]Последствия подтверждения:[/] вы возвращаетесь в уже существующую Обитель; ход GM не отправляется, client-owned auto refresh только очистит/обновит устаревшие trade requests и не создаст новый GM closure contract."
                : "[bold]Последствия подтверждения:[/] вы возвращаетесь в уже существующую Обитель; ход GM и новые pending GM contracts не создаются."
        };
        AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", reenterPreviewLines)))
        {
            Header = new PanelHeader(" ✨ Предпросмотр reenter_shining_abode ", Justify.Center),
            Border = BoxBorder.Double,
            BorderStyle = new Style(Color.Gold1),
            Padding = new Padding(2, 1),
            Expand = true
        });
        AnsiConsole.Write(new Panel(new Text(new JsonObject
        {
            ["operation"] = "reenter_shining_abode",
            ["gmTurnInvolved"] = false,
            ["before"] = new JsonObject
            {
                ["soulCurrentRealm"] = "Chaos Sea",
                ["shiningAvailability"] = GetNodeString(shiningRoot["availability"]) ?? "unknown"
            },
            ["after"] = new JsonObject
            {
                ["soulCurrentRealm"] = "Shining Abode",
                ["shiningAvailability"] = GetNodeString(normalizedRoot["availability"]) ?? "active"
            },
            ["returnCycleSync"] = new JsonObject
            {
                ["currentReturnCycleIdBefore"] = reentrySideEffects.BeforeReturnCycleId,
                ["currentReturnCycleIdAfter"] = reentrySideEffects.AfterReturnCycleId,
                ["gachaAttemptsCurrent"] = reentrySideEffects.GachaAttemptsCurrent,
                ["gachaAttemptsMaximum"] = reentrySideEffects.GachaAttemptsMaximum,
                ["scopeRotated"] = reentrySideEffects.ScopeRotated,
                ["statePath"] = ResourceMaterializationContract.StatePath,
                ["historyPath"] = ResourceMaterializationContract.HistoryPath
            },
            ["autoTradeRefresh"] = new JsonObject
            {
                ["pendingFile"] = ShiningTradeRequestState.PendingRequestsPath,
                ["tradeCycleId"] = reentrySideEffects.AutoTradeRefresh.TradeCycleId,
                ["createdRequestCount"] = reentrySideEffects.AutoTradeRefresh.CreatedRequestCount,
                ["stateWouldChange"] = reentrySideEffects.AutoTradeRefresh.StateChanged,
                ["pendingFileWouldChange"] = autoTradeChangesPendingFile,
                ["createsPendingGmContract"] = autoTradeCreatesPending,
                ["cleanupOnly"] = autoTradeCleanupOnly
            },
            ["affectedFiles"] = affectedFiles
        }.ToJsonString(JsonOpts)))
        {
            Header = new PanelHeader(" JSON audit ", Justify.Center),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.Gold1),
            Padding = new Padding(1, 1),
            Expand = true
        });

        var confirmReenter = AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title("[bold yellow]Подтвердить локальный возврат в Сияющую Обитель?[/]")
            .HighlightStyle(new Style(Color.Gold1))
            .AddChoices("✅ Да, вернуться", "← Отмена"));
        if (!confirmReenter.Contains("Да", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            if (!await ShiningReturnCycleResourceService.TryCommitAsync(
                    _fs,
                    returnCyclePlan))
            {
                AnsiConsole.MarkupLine("[red]Не удалось безопасно зафиксировать единый Shining/resource return-cycle plan. Состояние не изменилось либо откатилось к предыдущей версии.[/]");
                return;
            }
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            LogError(ex);
            AnsiConsole.MarkupLine("[red]Не удалось безопасно зафиксировать возвращение в Сияющую Обитель.[/]");
            return;
        }

        var autoRefresh = await ShiningTradeService.SyncAutoRefreshRequestsForCurrentCycleAsync(
            _fs,
            localResourceTurn);
        var returnSyncSummaryParts = new List<string>();
        if (reentrySideEffects.ScopeRotated)
        {
            returnSyncSummaryParts.Add(
                $"Синхронизирован сияющий return-cycle {reentrySideEffects.AfterReturnCycleId}: новый scope получил {reentrySideEffects.GachaAttemptsCurrent}/{reentrySideEffects.GachaAttemptsMaximum} попыток из общего resource ledger.");
        }
        if (autoRefresh.CreatedRequestCount > 0)
            returnSyncSummaryParts.Add($"Автоматически запрошено сияющих витрин: {autoRefresh.CreatedRequestCount}.");
        var returnSyncSummary = returnSyncSummaryParts.Count == 0
            ? null
            : string.Join(" ", returnSyncSummaryParts);
        await RefreshRuntimeStateAsync();
        GameInterface.RenderShiningAbodeReturnTransition();
        AnsiConsole.MarkupLine("[yellow]✨ Вы возвращаетесь в активную Сияющую Обитель.[/]");
        if (!string.IsNullOrWhiteSpace(returnSyncSummary))
            AnsiConsole.MarkupLine($"[dim]{GameInterface.EscapeMarkup(returnSyncSummary)}[/]");
    }

    private sealed record ShiningReentrySideEffectPreview(
        string BeforeReturnCycleId,
        string AfterReturnCycleId,
        decimal GachaAttemptsCurrent,
        decimal GachaAttemptsMaximum,
        bool ScopeRotated,
        ShiningTradeService.ShiningTradeAutoRefreshResult AutoTradeRefresh);

    private async Task<ShiningReentrySideEffectPreview> BuildShiningReentrySideEffectPreviewAsync(
        ShiningReturnCycleResourceFilePlan returnCyclePlan,
        int localResourceTurn)
    {
        var resourcePlan = returnCyclePlan.ResourcePlan ??
            throw new InvalidOperationException("Validated Shining return-cycle resource plan is missing.");
        var projectedShiningRoot = resourcePlan.ShiningAfterImage ??
            throw new InvalidOperationException("Validated Shining after-image is missing.");
        var projectedSoulRoot = returnCyclePlan.SoulAfterImage ??
            throw new InvalidOperationException("Validated soul after-image is missing.");
        var autoTradeRefresh = await ShiningTradeService.PreviewAutoRefreshRequestsForCurrentCycleAsync(
            _fs,
            projectedSoulRoot,
            projectedShiningRoot,
            localResourceTurn);

        return new ShiningReentrySideEffectPreview(
            string.IsNullOrWhiteSpace(resourcePlan.PreviousReturnCycleId)
                ? "(empty)"
                : resourcePlan.PreviousReturnCycleId,
            resourcePlan.CurrentReturnCycleId,
            returnCyclePlan.GachaAttemptsCurrent,
            returnCyclePlan.GachaAttemptsMaximum,
            resourcePlan.CycleChanged,
            autoTradeRefresh);
    }

    private async Task<bool> TryPerformOrdinaryReturnToChaosSeaFromShiningAbodeAsync()
    {
        if (!_stateManager.CurrentState.IsInShiningAbode)
            return false;

        var shiningRoot = await TryReadShiningAbodeStateRootAsync();
        if (shiningRoot == null)
            return false;

        var rawOwnerStateIssue = ShiningAbodeState.ValidateRawOwnerStateForActionableMode(shiningRoot);
        if (!string.IsNullOrWhiteSpace(rawOwnerStateIssue))
        {
            AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители повреждено; локальный выход в Море Хаоса заблокирован fail-closed до repair.[/]");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(rawOwnerStateIssue)}[/]");
            return false;
        }

        if (!string.Equals(GetNodeString(shiningRoot["availability"]), "active", StringComparison.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine("[yellow]Сияющая Обитель уже запечатана или недоступна для обычного выхода.[/]");
            return false;
        }

        if (shiningRoot["preparedIncarnationPackage"] != null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя покинуть Сияющую Обитель, пока frozen package ожидает bootstrap.[/]");
            return false;
        }

        if (shiningRoot["pendingNativeFactionDiscovery"] is not null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока legacy pendingNativeFactionDiscovery non-null или повреждён. Сначала дождитесь закрытия или repair/refund.[/]");
            AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(ShiningAbodeState.StatePath)}.pendingNativeFactionDiscovery[/]");
            return false;
        }

        var activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
            _fs,
            "закройте активный духовный конфликт через mode=resolve или mode=repair_cancel перед return_to_chaos_sea");
        if (activeConflictBlocker != null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока активный духовный конфликт не закрыт.[/]");
            AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(activeConflictBlocker)}[/]");
            return false;
        }

        var blockingPendingContracts = await GetBlockingShiningPendingContractPathsAsync();
        if (blockingPendingContracts.Count > 0)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока есть активные Shining pending contracts. Сначала дождитесь их закрытия или repair.[/]");
            foreach (var path in blockingPendingContracts)
                AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(path)}[/]");
            return false;
        }

        {
        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        Exception? publicationUncertainty = null;
        try
        {

            activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
                _fs,
                "закройте активный духовный конфликт через mode=resolve или mode=repair_cancel перед return_to_chaos_sea");
            blockingPendingContracts = await GetBlockingShiningPendingContractPathsCoreAsync(
                deleteEmptyFiles: false);
            if (activeConflictBlocker != null || blockingPendingContracts.Count > 0)
            {
                AnsiConsole.MarkupLine("[yellow]Состояние изменилось перед фиксацией выхода: появился активный conflict/pending contract. Возврат отменён.[/]");
                return false;
            }

            var previousShiningJson = await _fs.ReadFileAsync(
                writeLease,
                ShiningAbodeState.StatePath);
            if (string.IsNullOrWhiteSpace(previousShiningJson))
                return false;
            try
            {
                shiningRoot = JsonNode.Parse(previousShiningJson) as JsonObject
                    ?? throw new InvalidOperationException("shining_abode_state.json должен быть object root.");
            }
            catch
            {
                AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители изменилось или повреждено перед фиксацией выхода.[/]");
                return false;
            }

            rawOwnerStateIssue = ShiningAbodeState.ValidateRawOwnerStateForActionableMode(shiningRoot);
            if (!string.IsNullOrWhiteSpace(rawOwnerStateIssue) ||
                !string.Equals(GetNodeString(shiningRoot["availability"]), "active", StringComparison.OrdinalIgnoreCase) ||
                shiningRoot["preparedIncarnationPackage"] != null ||
                shiningRoot["pendingNativeFactionDiscovery"] is not null)
            {
                AnsiConsole.MarkupLine("[yellow]Состояние Сияющей Обители изменилось перед фиксацией выхода. Возврат отменён fail-closed.[/]");
                return false;
            }

            var previousSoulJson = await _fs.ReadFileAsync(
                writeLease,
                "game_state/meta/soul_state.json");
            if (string.IsNullOrWhiteSpace(previousSoulJson))
            {
                AnsiConsole.MarkupLine("[red]Не удалось подтвердить текущий realm души. Возврат в Море Хаоса отменён.[/]");
                return false;
            }

            JsonObject soulRoot;
            try
            {
                soulRoot = JsonNode.Parse(previousSoulJson) as JsonObject
                    ?? throw new InvalidOperationException("soul_state.json должен быть object root.");
            }
            catch
            {
                AnsiConsole.MarkupLine("[red]soul_state.json повреждён и не позволяет безопасно запечатать Сияющую Обитель.[/]");
                return false;
            }

            ShiningAbodeState.SealForChaosSeaReturn(shiningRoot);
            soulRoot["currentRealm"] = "Chaos Sea";
            soulRoot["enlightenment"] = CreateNewCycleEnlightenmentResetObject();
            soulRoot["soulProgression"] = CreateNewCycleSoulProgressionResetObject();
            var acceptedSoulRoot = GuardianPolicyContracts.CreateCanonicalSoulStateWriteRoot(soulRoot);
            try
            {
                var acceptedProfilesRoot = await BuildPlayerSoulRealmAfterImageAsync(
                    "Chaos Sea",
                    writeLease);
                var resourcePlan = await AfterlifeOwnerResourceStateService.BuildAsync(
                    _fs,
                    writeLease,
                    new AfterlifeOwnerResourceAcceptedState(
                        Profiles: acceptedProfilesRoot,
                        SoulState: acceptedSoulRoot,
                        ShiningAbode: shiningRoot),
                    Math.Max(1, _gameLoop.TurnNumber + 1));
                if (!resourcePlan.IsValid)
                {
                    var issueSummary = string.Join(
                        "; ",
                        resourcePlan.Issues.Select(issue =>
                            $"{issue.Code}: {issue.Actual ?? issue.Message}"));
                    _logger.LogWarning(
                        "Shining-to-Chaos transition rejected by common resource authority: {Issues}",
                        issueSummary);
                    AnsiConsole.MarkupLine(
                        $"[red]Единый owner/resource plan отклонил переход: {Markup.Escape(issueSummary)}[/]");
                    return false;
                }
                if (!await AfterlifeOwnerResourceStateService.TryCommitAsync(
                        _fs,
                        writeLease,
                        resourcePlan))
                {
                    AnsiConsole.MarkupLine("[red]Не удалось безопасно зафиксировать возвращение в Море Хаоса. Состояние откатилось к предыдущей версии.[/]");
                    return false;
                }
            }
            catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
            {
                LogError(ex);
                AnsiConsole.MarkupLine("[red]Не удалось безопасно зафиксировать возвращение в Море Хаоса.[/]");
                return false;
            }
        }
        catch (CoordinatedStatePublicationUncertainException failure)
        {
            publicationUncertainty = failure;
            throw;
        }
        finally
        {
            await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(
                _fs, writeLease, completed: false, operationFailure: publicationUncertainty);
        }
        }

        await RefreshRuntimeStateAsync();
        return true;
    }

    private static JsonObject CreateNewCycleEnlightenmentResetObject() => new()
    {
        ["currentTier"] = "Новичок",
        ["experience"] = 0,
        ["level"] = 0,
        ["progressPercent"] = 0
    };

    private static JsonObject CreateNewCycleSoulProgressionResetObject() => new()
    {
        ["tier"] = 0,
        ["tierName"] = "Новичок",
        ["progressPercent"] = 0,
        ["totalExperience"] = 0,
        ["experienceInCurrentTier"] = 0
    };

    private Task<IReadOnlyList<string>> GetBlockingShiningPendingContractPathsAsync() =>
        GetBlockingShiningPendingContractPathsCoreAsync(deleteEmptyFiles: true);

    private async Task<IReadOnlyList<string>> GetBlockingShiningPendingContractPathsCoreAsync(bool deleteEmptyFiles)
    {
        var paths = new[]
        {
            ShiningCoreActionRequestState.PendingActionsRequestPath,
            ShiningTradeRequestState.PendingRequestsPath,
            ShiningFactionRequestState.PendingFoundingsRequestPath,
            ShiningFactionRequestState.PendingRealignmentsRequestPath,
            ShiningFactionRequestState.PendingLeadershipTransitionsRequestPath
        };

        var blockingPaths = new List<string>();
        foreach (var path in paths)
        {
            var state = await ClassifyRequestsPendingFileAsync(path);
            if (state == RequestsPendingFileState.ActiveOrMalformed)
                blockingPaths.Add(await DescribeBlockingShiningPendingContractAsync(path));
            else if (state == RequestsPendingFileState.ValidEmpty && deleteEmptyFiles)
                _fs.DeleteFile(path);
        }

        var sourceOfLightState = await SourceOfLightCapstoneState.ReadRequestStateAsync(_fs);
        if (sourceOfLightState.Exists)
            blockingPaths.Add(DescribeBlockingSourceOfLightPendingContract(sourceOfLightState));

        var sarefWingsState = await SarefMainStoryState.ReadWingsInfiltrationRequestStateAsync(_fs);
        if (sarefWingsState.Exists)
            blockingPaths.Add(DescribeBlockingSarefWingsPendingContract(sarefWingsState));

        return blockingPaths;
    }

    private static string DescribeBlockingSourceOfLightPendingContract(
        SourceOfLightCapstoneState.SourceOfLightCapstoneReadState state)
    {
        if (state.IsMalformed || state.Request == null)
        {
            return $"{SourceOfLightCapstoneState.PendingRequestPath}: malformed Source of Light capstone pending contract\n" +
                   "  закрытие: repair pending_source_of_light_capstone.json or close it through the Source of Light capstone scene before Soul Gates / return_to_chaos_sea";
        }

        var request = state.Request;
        return string.Join("\n", new[]
        {
            $"{SourceOfLightCapstoneState.PendingRequestPath}: active Source of Light capstone pending contract blocks Soul Gates",
            "  закрытие: Source of Light scene + sourceOfLightCapstone.completed + light_incarnate + source_of_light_incarnated_light",
            $"  request: requestId={request.RequestId}; radiance={request.RadianceExperienceAtRequest}/tier {request.RadianceTierAtRequest}; passive={request.RewardPassiveId}; relic={request.RewardRelicId}",
            $"  root full payload: {state.RawPayload}"
        });
    }

    private static string DescribeBlockingSarefWingsPendingContract(
        SarefMainStoryState.SarefWingsInfiltrationReadState state)
    {
        if (state.IsMalformed || state.Request == null)
        {
            return $"{SarefMainStoryState.PendingWingsInfiltrationPath}: malformed Saref Wings infiltration pending contract\n" +
                   "  закрытие: repair pending_saref_wings_infiltration.json or close it through sarefMainStoryUpdate before Soul Gates / return_to_chaos_sea";
        }

        var request = state.Request;
        return string.Join("\n", new[]
        {
            $"{SarefMainStoryState.PendingWingsInfiltrationPath}: active Saref Wings infiltration pending contract blocks Soul Gates",
            "  закрытие: sarefMainStoryUpdate.mode=reveal_wings/refuse_wings/block_wings + matching wingsInfiltration closure",
            $"  request: requestId={SarefMainStoryState.GetNodeString(request["requestId"])}; routeSafety={SarefMainStoryState.GetNodeString(request["routeSafety"])}; entryMode={SarefMainStoryState.GetNodeString(request["entryMode"])}",
            $"  root full payload: {state.RawPayload}"
        });
    }

    private async Task<string> DescribeBlockingShiningPendingContractAsync(string path)
    {
        var json = await _fs.ReadFileAsync(path);
        if (string.IsNullOrWhiteSpace(json))
            return $"{path}: empty/malformed Shining pending contract\n  закрытие: repair or remove the malformed file before Soul Gates";

        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
                return $"{path}: malformed Shining pending contract root\n  закрытие: repair JSON object before Soul Gates";

            if (root["requests"] is not JsonArray requests)
                return $"{path}: malformed Shining pending contract root: missing requests[] array\n  закрытие: repair or remove the malformed file before Soul Gates";

            if (requests.Count == 0)
                return $"{path}: empty Shining pending contract\n  закрытие: repair or remove the empty file before Soul Gates";

            var closure = DescribeShiningPendingClosure(path);
            var payloads = requests.Select((node, index) => (Node: node as JsonObject, Index: (int?)index)).ToArray();

            var lines = new List<string>
            {
                $"{path}: active Shining pending contract blocks Soul Gates",
                $"  закрытие: {closure}"
            };

            foreach (var (node, index) in payloads)
            {
                if (node == null)
                {
                    lines.Add($"  request[{index ?? 0}]: malformed request entry");
                    continue;
                }

                var requestLabel = index.HasValue ? $"requests[{index.Value}]" : "root";
                var summary = BuildShiningPendingBlockerIdentitySummary(node);
                lines.Add($"  {requestLabel}: {(string.IsNullOrWhiteSpace(summary) ? "inspect full payload" : summary)}");
                lines.Add($"  {requestLabel} full payload: {node.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)}");
            }

            return string.Join("\n", lines);
        }
        catch
        {
            return $"{path} (malformed or unreadable)";
        }
    }

    private static string DescribeShiningPendingClosure(string path) =>
        path switch
        {
            _ when string.Equals(path, ShiningCoreActionRequestState.PendingActionsRequestPath, StringComparison.OrdinalIgnoreCase) =>
                "shining_abode_state.coreActionReceipts[] + exact canonical state projection; receipt echoes actionType, target ids, quoted costs, selected ids and generated ids",
            _ when string.Equals(path, ShiningTradeRequestState.PendingRequestsPath, StringComparison.OrdinalIgnoreCase) =>
                "faction tradeInventory + tradeInventoryReceipts[] with derived tier/slots/rarity/service multiplier and unique relic ids",
            _ when string.Equals(path, ShiningFactionRequestState.PendingFoundingsRequestPath, StringComparison.OrdinalIgnoreCase) =>
                "halls[]/factions[] materialization + factionFoundingReceipts[] + supporter resident alignment",
            _ when string.Equals(path, ShiningFactionRequestState.PendingRealignmentsRequestPath, StringComparison.OrdinalIgnoreCase) =>
                "resident Shining faction fields + factionRealignmentReceipts[]",
            _ when string.Equals(path, ShiningFactionRequestState.PendingLeadershipTransitionsRequestPath, StringComparison.OrdinalIgnoreCase) =>
                "faction.leadership + leadershipReceipts[] + leadershipHistory[] + radiant actor registry if applicable",
            _ => "matching Shining receipt/canonical state projection"
        };

    private static string BuildShiningPendingBlockerIdentitySummary(JsonObject payload)
    {
        var keys = new[]
        {
            "requestId", "actionType", "status", "factionId", "factionName", "sourceFactionId", "targetFactionId",
            "projectId", "projectDisplayName", "relicId", "relicName", "returnCycleId", "targetFormTag",
            "residentId", "residentName", "actorId", "candidateActorId", "transitionMode",
            "proposedFactionId", "proposedHallId", "proposedHallName", "supportingResidentIds",
            "quotedCostFeathers", "quotedCostLightSparks", "costFeathers", "costLightSparks",
            "derivedTradeTier", "derivedTradeSlotCount", "derivedRarityCeiling", "derivedServiceMultiplier",
            "radianceTierAtRequest", "projectedGachaBonusSteps", "sourceDraftVersion", "selectedCardIds",
            "createdAtTurn", "createdAtUtc"
        };

        var parts = new List<string>();
        foreach (var key in keys)
        {
            var value = FormatShiningPendingBlockerValue(payload[key]);
            if (!string.IsNullOrWhiteSpace(value))
                parts.Add($"{key}={value}");
        }

        return string.Join(", ", parts);
    }

    private static string FormatShiningPendingBlockerValue(JsonNode? node)
    {
        if (node == null)
            return string.Empty;

        if (node is JsonArray array)
        {
            var values = array
                .Select(FormatShiningPendingBlockerValue)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToArray();
            return values.Length == 0 ? string.Empty : $"[{string.Join(", ", values)}]";
        }

        if (node is JsonObject)
            return "{...}";

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
                return text ?? string.Empty;
            if (value.TryGetValue<int>(out var intValue))
                return intValue.ToString();
            if (value.TryGetValue<long>(out var longValue))
                return longValue.ToString();
            if (value.TryGetValue<double>(out var doubleValue))
                return doubleValue.ToString("0.###");
            if (value.TryGetValue<bool>(out var boolValue))
                return boolValue ? "true" : "false";
        }

        return string.Empty;
    }

    private enum RequestsPendingFileState
    {
        Absent,
        ValidEmpty,
        ActiveOrMalformed
    }

    private async Task<RequestsPendingFileState> ClassifyRequestsPendingFileAsync(string path)
    {
        if (!_fs.FileExists(path))
            return RequestsPendingFileState.Absent;

        var json = await _fs.ReadFileAsync(path);
        if (string.IsNullOrWhiteSpace(json))
            return RequestsPendingFileState.ActiveOrMalformed;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("requests", out var requestsNode) ||
                requestsNode.ValueKind != JsonValueKind.Array)
            {
                return RequestsPendingFileState.ActiveOrMalformed;
            }

            return requestsNode.GetArrayLength() == 0
                ? RequestsPendingFileState.ValidEmpty
                : RequestsPendingFileState.ActiveOrMalformed;
        }
        catch
        {
            return RequestsPendingFileState.ActiveOrMalformed;
        }
    }

    private async Task HandleReturnToChaosSeaFromShiningAbode()
    {
        if (!await ConfirmOrdinaryReturnToChaosSeaFromShiningAbodeAsync())
            return;

        if (!await TryPerformOrdinaryReturnToChaosSeaFromShiningAbodeAsync())
            return;

        GameInterface.RenderRealmTransition(true, _inputSource);
        AnsiConsole.MarkupLine("[blue]🌊 Сияющая Обитель запечатана. Вы возвращаетесь в Море Хаоса.[/]");
    }

    private async Task<bool> ConfirmOrdinaryReturnToChaosSeaFromShiningAbodeAsync()
    {
        if (!_stateManager.CurrentState.IsInShiningAbode)
            return false;

        var shiningRoot = await TryReadShiningAbodeStateRootAsync();
        if (shiningRoot == null)
            return false;

        var rawOwnerStateIssue = ShiningAbodeState.ValidateRawOwnerStateForActionableMode(shiningRoot);
        if (!string.IsNullOrWhiteSpace(rawOwnerStateIssue))
        {
            AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители повреждено; локальный выход в Море Хаоса заблокирован fail-closed до repair.[/]");
            AnsiConsole.MarkupLine($"[dim]{Markup.Escape(rawOwnerStateIssue)}[/]");
            return false;
        }

        if (!string.Equals(GetNodeString(shiningRoot["availability"]), "active", StringComparison.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine("[yellow]Сияющая Обитель уже запечатана или недоступна для обычного выхода.[/]");
            return false;
        }

        if (shiningRoot["preparedIncarnationPackage"] != null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя покинуть Сияющую Обитель, пока frozen package ожидает bootstrap.[/]");
            return false;
        }

        if (shiningRoot["pendingNativeFactionDiscovery"] is not null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока legacy pendingNativeFactionDiscovery non-null или повреждён. Сначала дождитесь закрытия или repair/refund.[/]");
            AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(ShiningAbodeState.StatePath)}.pendingNativeFactionDiscovery[/]");
            return false;
        }

        var activeConflictBlocker = await AfterlifeSpiritualConflictState.TryDescribeActiveConflictBlockerAsync(
            _fs,
            "закройте активный духовный конфликт через mode=resolve или mode=repair_cancel перед return_to_chaos_sea");
        if (activeConflictBlocker != null)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока активный духовный конфликт не закрыт.[/]");
            AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(activeConflictBlocker)}[/]");
            return false;
        }

        var blockingPendingContracts = await GetBlockingShiningPendingContractPathsCoreAsync(deleteEmptyFiles: false);
        if (blockingPendingContracts.Count > 0)
        {
            AnsiConsole.MarkupLine("[yellow]Нельзя запечатать Сияющую Обитель, пока есть активные Shining pending contracts. Сначала дождитесь их закрытия или repair.[/]");
            foreach (var path in blockingPendingContracts)
                AnsiConsole.MarkupLine($"[dim]• {Markup.Escape(path)}[/]");
            return false;
        }

        var previousSoulJson = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
        if (string.IsNullOrWhiteSpace(previousSoulJson))
        {
            AnsiConsole.MarkupLine("[red]Не удалось подтвердить текущий realm души. Возврат в Море Хаоса отменён.[/]");
            return false;
        }

        JsonObject soulRoot;
        try
        {
            soulRoot = JsonNode.Parse(previousSoulJson) as JsonObject
                ?? throw new InvalidOperationException("soul_state.json должен быть object root.");
        }
        catch
        {
            AnsiConsole.MarkupLine("[red]soul_state.json повреждён и не позволяет безопасно запечатать Сияющую Обитель.[/]");
            return false;
        }

        var projectedShiningRoot = shiningRoot.DeepClone() as JsonObject ?? new JsonObject();
        var projectedSoulRoot = soulRoot.DeepClone() as JsonObject ?? new JsonObject();
        var beforeSoulRealm = GetNodeString(soulRoot["currentRealm"]) ?? "unknown";
        var beforeShiningAvailability = GetNodeString(shiningRoot["availability"]) ?? "unknown";
        var beforeEnlightenment = soulRoot["enlightenment"]?.DeepClone();
        var beforeSoulProgression = soulRoot["soulProgression"]?.DeepClone();
        var beforeInkFeathers = soulRoot["inkFeathers"]?.DeepClone();
        var resetEnlightenment = CreateNewCycleEnlightenmentResetObject();
        var resetSoulProgression = CreateNewCycleSoulProgressionResetObject();
        ShiningAbodeState.SealForChaosSeaReturn(projectedShiningRoot);
        projectedSoulRoot["currentRealm"] = "Chaos Sea";
        projectedSoulRoot["enlightenment"] = resetEnlightenment.DeepClone();
        projectedSoulRoot["soulProgression"] = resetSoulProgression.DeepClone();

        var afterShiningAvailability = GetNodeString(projectedShiningRoot["availability"]) ?? ShiningAbodeState.AvailabilitySealedUntilNextAscension;
        var previewLines = new List<string>
        {
            "[bold blue]Выход из Сияющей Обители в Море Хаоса[/]",
            "",
            "[bold]Тип изменения:[/] client-local coordinated write; GM turn не отправляется.",
            "[bold]Это Новый Цикл Сияющей Обители: Просветление сбрасывается, Чернильные Перья сохраняются.[/]",
            "[bold]Before -> after:[/]",
            $"  • soul_state.currentRealm: {Markup.Escape(beforeSoulRealm)} -> Chaos Sea",
            $"  • soul_state.enlightenment: {Markup.Escape(FormatCompactJsonForPreview(beforeEnlightenment))} -> {Markup.Escape(resetEnlightenment.ToJsonString(JsonOpts))}",
            $"  • soul_state.soulProgression: {Markup.Escape(FormatCompactJsonForPreview(beforeSoulProgression))} -> {Markup.Escape(resetSoulProgression.ToJsonString(JsonOpts))}",
            $"  • soul_state.inkFeathers: {Markup.Escape(FormatCompactJsonForPreview(beforeInkFeathers))} -> preserved unchanged",
            $"  • shining_abode_state.availability: {Markup.Escape(beforeShiningAvailability)} -> {Markup.Escape(afterShiningAvailability)}",
            "",
            "[bold]Блокеры уже проверены:[/]",
            "  • currentRealm == Shining Abode",
            "  • shining_abode_state.availability == active",
            "  • preparedIncarnationPackage отсутствует",
            "  • legacy pendingNativeFactionDiscovery отсутствует",
            "  • pending_shining_abode_actions.json / trade / founding / realignment / leadership / Source of Light отсутствуют или пусты",
            "",
            "[bold]Affected files:[/]",
            $"  • {ShiningAbodeState.StatePath} [dim](availability seal for Chaos Sea return)[/]",
            "  • game_state/meta/soul_state.json [dim](currentRealm -> Chaos Sea; enlightenment/soulProgression reset; Ink Feathers preserved)[/]",
            "",
            "[bold]Последствия подтверждения:[/] вы покинете активную Обитель; возврат обратно пойдёт через /reenter_shining_abode с отдельным preview."
        };
        AnsiConsole.Write(new Panel(GameInterface.SafeMarkup(string.Join("\n", previewLines)))
        {
            Header = new PanelHeader(" 🌊 Предпросмотр return_to_chaos_sea ", Justify.Center),
            Border = BoxBorder.Double,
            BorderStyle = new Style(Color.SteelBlue1),
            Padding = new Padding(2, 1),
            Expand = true
        });
        AnsiConsole.Write(new Panel(new Text(new JsonObject
        {
            ["operation"] = "return_to_chaos_sea",
            ["gmTurnInvolved"] = false,
            ["before"] = new JsonObject
            {
                ["soulCurrentRealm"] = beforeSoulRealm,
                ["shiningAvailability"] = beforeShiningAvailability,
                ["preparedIncarnationPackagePresent"] = shiningRoot["preparedIncarnationPackage"] != null,
                ["enlightenment"] = beforeEnlightenment,
                ["soulProgression"] = beforeSoulProgression,
                ["inkFeathers"] = beforeInkFeathers
            },
            ["after"] = new JsonObject
            {
                ["soulCurrentRealm"] = "Chaos Sea",
                ["shiningAvailability"] = afterShiningAvailability,
                ["enlightenment"] = resetEnlightenment.DeepClone(),
                ["soulProgression"] = resetSoulProgression.DeepClone(),
                ["inkFeathers"] = beforeInkFeathers?.DeepClone(),
                ["inkFeathersPreserved"] = true
            },
            ["blockersChecked"] = new JsonArray(
                JsonValue.Create("currentRealm == Shining Abode"),
                JsonValue.Create("shining_abode_state.availability == active"),
                JsonValue.Create("preparedIncarnationPackage absent"),
                JsonValue.Create("legacy pendingNativeFactionDiscovery absent"),
                JsonValue.Create("no active or malformed Shining pending request files")),
            ["affectedFiles"] = new JsonArray(
                JsonValue.Create(ShiningAbodeState.StatePath),
                JsonValue.Create("game_state/meta/soul_state.json"))
        }.ToJsonString(JsonOpts)))
        {
            Header = new PanelHeader(" JSON audit ", Justify.Center),
            Border = BoxBorder.Rounded,
            BorderStyle = new Style(Color.SteelBlue1),
            Padding = new Padding(1, 1),
            Expand = true
        });

        var confirmReturn = AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title("[bold blue]Подтвердить локальный выход в Море Хаоса?[/]")
            .HighlightStyle(new Style(Color.SteelBlue1))
            .AddChoices("✅ Да, выйти", "← Отмена"));
        return confirmReturn.Contains("Да", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatCompactJsonForPreview(JsonNode? node) =>
        node == null ? "null" : node.ToJsonString(JsonOpts);

    private async Task HandleNewGamePlus()
    {
        await HandleReturnToChaosSeaFromShiningAbode();
    }

    private async Task<JsonObject?> TryReadShiningAbodeStateRootAsync()
    {
        var json = await _fs.ReadFileAsync("game_state/meta/shining_abode_state.json");
        if (string.IsNullOrWhiteSpace(json))
        {
            AnsiConsole.MarkupLine("[yellow]Не найден state Сияющей Обители.[/]");
            return null;
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch
        {
            AnsiConsole.MarkupLine("[red]Состояние Сияющей Обители повреждено и не может быть прочитано.[/]");
            return null;
        }
    }

    private async Task<JsonObject?> TryReadSoulStateRootAsync()
    {
        var json = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private async Task WriteJsonObjectAsync(string path, JsonObject root)
    {
        await _fs.WriteFileAtomicAsync(path, root.ToJsonString(JsonOpts));
    }

    private static string GetNodeString(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text ?? "";

        return "";
    }

    private static int ReadIntNode(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<int>(out var intValue))
            return intValue;

        return 0;
    }

    /// <summary>Preserves the load decision while rebinding only its established generation.</summary>
    /// <param name="saveFilePath">The selected archive, independent of save-list summary metadata.</param>
    /// <returns>The typed decision; blocked continuation is retained for this process until restart.</returns>
    internal async Task<LoadReplacementResult> LoadSelectedSaveAndRebindRuntimeAsync(string saveFilePath)
    {
        if (_blockedLoadContinuation is { } blocked) return blocked;
        LoadReplacementResult result;
        try
        {
            result = await _saveLoad.LoadGameWithAdmissionAsync(saveFilePath, async writeLease =>
            {
                if (BrowserPendingTurnInspector.Build(_fs, writeLease).HasActiveGmTurn)
                    throw new InvalidOperationException("Загрузка недоступна до завершения текущего хода.");
                var owner = await new LocalUiSessionLockService(_fs).InspectForSessionReplacementAsync(writeLease);
                if (owner is { IsStale: false })
                    throw new InvalidOperationException("Другой интерфейс занят текущей главой.");
            });
        }
        catch (Exception failure)
        {
            result = new(LoadReplacementDisposition.Uncertain, null, null, true, failure, true);
        }
        if (result.Disposition == LoadReplacementDisposition.Committed && !result.ContinuationBlocked)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(result.EstablishedGeneration))
                    throw new InvalidDataException("Committed load did not establish a generation.");
                await RebindRuntimeAfterSessionReplacementAsync(result.EstablishedGeneration);
            }
            catch (Exception failure) { result = result.WithFollowUp(failure, blocksContinuation: true); }
        }
        RetainConsoleLoadBlock(result);
        return result;
    }

    /// <summary>Stops both an existing loop and every new continuation after unresolved load follow-up.</summary>
    /// <param name="result">The load decision whose identity must remain intact.</param>
    private void RetainConsoleLoadBlock(LoadReplacementResult result)
    {
        if (!result.ContinuationBlocked && result.Disposition != LoadReplacementDisposition.Uncertain) return;
        _blockedLoadContinuation = result;
        _inGame = false;
        _gameLoop.SetSession(string.Empty, 0);
        _lastResponse = null;
        _pendingImagePrompt = null;
        _explorer.ForgetSessionTransientState();
        _mainMenuSessionWarning = DescribeConsoleLoadOutcome(result);
    }

    /// <summary>Completes required console refresh without erasing an already confirmed replacement.</summary>
    /// <param name="result">The established typed result after runtime rebind.</param>
    /// <returns>The same decision with additional blocked follow-up if required refresh fails.</returns>
    internal static bool IsCleanMortalLoadedCanonicalCandidate(LoadReplacementResult result, string realm)
        => result is { Disposition: LoadReplacementDisposition.Committed, NeedsFollowUp: false, ContinuationBlocked: false }
            && RealmSemantics.IsMortalRealm(realm);

    internal async Task<LoadReplacementResult> PrepareLoadedConsoleContinuationAsync(LoadReplacementResult result)
    {
        if (result.Disposition != LoadReplacementDisposition.Committed || result.ContinuationBlocked) return result;
        try
        {
            await SessionOperationContext.RunBoundAsync(_fs, result.EstablishedGeneration!, async () =>
            {
                var loadedCanonical = IsCleanMortalLoadedCanonicalCandidate(result, _stateManager.CurrentState.CurrentRealm);
                if (loadedCanonical)
                    await _validator.RequireLoadedCanonicalIdleAsync(result.EstablishedGeneration!);
                if (!await WriteGameSettingsForGm())
                    throw new InvalidOperationException("Loaded settings require follow-up.");
                await NormalizeRuntimeUiArtifactsAsync();
                _lastResponse = await BuildGameResponseFromFiles();
                if (!await ValidateCurrentGameStateOrShowErrorsAsync("загрузки сохранения",
                    loadedCanonicalGeneration: loadedCanonical ? result.EstablishedGeneration : null))
                    throw new InvalidOperationException("Loaded state requires follow-up.");
            });
        }
        catch (Exception failure) { result = result.WithFollowUp(failure, blocksContinuation: true); }
        RetainConsoleLoadBlock(result);
        return result;
    }

    /// <summary>Describes commitment separately from safe continuation, without exposing diagnostic paths.</summary>
    /// <param name="result">The exact load decision.</param>
    /// <returns>Player-facing text that never promises a blind repeat of an uncertain load.</returns>
    private static string DescribeConsoleLoadOutcome(LoadReplacementResult result)
    {
        var message = result.Disposition switch
        {
            LoadReplacementDisposition.Committed => "Сохранение загружено.",
            LoadReplacementDisposition.RolledBack => "Загрузка отменена. Прежняя глава восстановлена.",
            LoadReplacementDisposition.Uncertain => "Исход загрузки пока не подтверждён.",
            _ => "Сохранение не загружено. Текущая глава не заменена."
        };
        if (result.ContinuationBlocked || result.Disposition == LoadReplacementDisposition.Uncertain)
            return message + " Продолжение остановлено. Перезапустите игру для проверки состояния; не повторяйте загрузку вслепую.";
        return result.NeedsFollowUp ? message + " Требуется служебная проверка завершения операции." : message;
    }

    private async Task<List<SaveInfo>> ReadConsoleSaveCatalogAsync()
    {
        var saves = new List<SaveInfo>();
        foreach (var directory in new[] { "saves/manual_saves", "saves/autosaves", "saves/checkpoint_saves" })
            saves.AddRange(await _saveLoad.GetAvailableSavesAsync(directory));
        return saves;
    }

    private async Task LoadGameFlow(bool fromInGameOptions = false)
    {
        SpectreConsoleSafe.Clear();
        AnsiConsole.Write(new Rule("[cyan]📂 Загрузка игры[/]").RuleStyle("cyan"));
        AnsiConsole.WriteLine();

        // Only the active Options catalog joins the current main. Finish its
        // operation before either menu input or the distinct Load lifecycle.
        var allSaves = fromInGameOptions
            ? await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, ReadConsoleSaveCatalogAsync,
                beforeCurrentGeneration: lease =>
                {
                    if (_fs.ReadExistingSessionGeneration(lease) is null)
                        throw new InvalidDataException("The in-game Save catalog requires an existing session generation.");
                    return Task.CompletedTask;
                })
            : await ReadConsoleSaveCatalogAsync();

        if (allSaves.Count == 0)
        {
            AnsiConsole.MarkupLine($"[yellow]{_loc.T("no_saves")}[/]");
            AnsiConsole.MarkupLine($"[grey]{_loc.T("press_any_key")}[/]");
            _inputSource.ReadKey(intercept: true);
            return;
        }

        var choices = allSaves.Select(s =>
        {
            var meta = s.Metadata;
            var name = meta?.SaveName ?? Path.GetFileNameWithoutExtension(s.FileName);
            var turn = meta?.TurnNumber ?? 0;
            var loc = meta?.CurrentLocation ?? "?";
            var date = meta?.Timestamp.ToString("dd.MM.yyyy HH:mm") ?? "?";
            var size = s.FileSize / 1024;
            return $"{name} | Ход {turn} | {loc} | {date} | {size}KB";
        }).Append(_loc.T("back")).ToArray();

        var selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[cyan]Выберите сохранение:[/]")
                .HighlightStyle(new Style(Color.Cyan1))
                .PageSize(15)
                .AddChoices(choices));

        if (selected == _loc.T("back")) return;

        var idx = Array.IndexOf(choices, selected);
        if (idx < 0 || idx >= allSaves.Count) return;

        var saveInfo = allSaves[idx];

        var result = await LoadSelectedSaveWithMainLifecycleAsync(saveInfo.FileName);
        var color = result.ContinuationBlocked ? "yellow" :
            result.Disposition == LoadReplacementDisposition.Committed ? "green" : "red";
        AnsiConsole.MarkupLine($"[{color}]{Markup.Escape(DescribeConsoleLoadOutcome(result))}[/]");
        if(_consoleLoadMainState is BookOfEternityClient.Services.GmRuntime.GmLoadMainState.Stopped or
            BookOfEternityClient.Services.GmRuntime.GmLoadMainState.Uncertain)
            AnsiConsole.MarkupLine("[yellow]Запуск новой сессии ГМа не подтверждён. Продолжение остановлено.[/]");
        if(_consoleLoadMainState==BookOfEternityClient.Services.GmRuntime.GmLoadMainState.StartedNotReady)
            AnsiConsole.MarkupLine("[yellow]Новая сессия ГМа запущена; ожидается подтверждение готовности оператора.[/]");
        if (result.Disposition == LoadReplacementDisposition.Committed && !result.ContinuationBlocked)
        {
            await Task.Delay(1000);
            // An in-game load resumes its existing loop, rather than nesting a second loop.
            if (!_inGame) await EnterGameLoop();
        }
        else _inputSource.ReadKey(intercept: true);
    }

}

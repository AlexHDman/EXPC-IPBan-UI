using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public sealed class UiActionStateTests
{
    [Theory]
    [InlineData("do-install")][InlineData("do-profile")][InlineData("apply-preset")][InlineData("refresh")]
    [InlineData("do-service")][InlineData("do-restart")][InlineData("unban-selected")][InlineData("latest")]
    [InlineData("add-white")][InlineData("remove-white")][InlineData("repair")][InlineData("reinstall")]
    public void RoutineActionsDoNotRequireConfirmation(string action) => Assert.False(UiActionState.RequiresConfirmation(action));
    [Theory][InlineData("force")][InlineData("do-remove")]
    public void DestructiveActionsRetainConfirmation(string action) => Assert.True(UiActionState.RequiresConfirmation(action));
    [Fact] public void LiveStripIsHiddenIdleAndCompletedButRetainsAnError()
    {
        var state = new UiActionState(); Assert.False(state.ShowOperationStrip);
        state.TryBegin(new("check", "refresh", "Refresh")); Assert.True(state.ShowOperationStrip);
        state.Complete(UiActionPhase.Success, "Done"); Assert.False(state.ShowOperationStrip);
        state.TryBegin(new("check", "refresh", "Refresh")); state.Complete(UiActionPhase.Error, "Error"); Assert.True(state.ShowOperationStrip);
    }
    private static UiActionRequest Request => new("whitelist", "add-white", "Добавление IP", "192.0.2.10");

    [Fact]
    public void NewStateIsIdleWithoutPendingWork()
    {
        var state = new UiActionState();
        Assert.Equal(UiActionPhase.Idle, state.Current.Phase);
        Assert.False(state.IsBusy);
        Assert.Null(state.Pending);
        Assert.Equal(ActionStatus.Idle, state.ForPage("whitelist"));
    }

    [Fact]
    public void ConfirmationDoesNotStartOperationOrAllowOrdinaryBypass()
    {
        var state = new UiActionState();
        Assert.True(state.RequestConfirmation(Request, "Подтвердите добавление."));
        Assert.False(state.IsBusy);
        Assert.Equal(UiActionPhase.Info, state.Current.Phase);
        Assert.False(state.TryBegin(Request));
        Assert.False(state.TryBegin(new("service", "service", "Служба")));
        Assert.NotNull(state.Pending);
    }

    [Fact]
    public void ConfirmExecutesOnlyCapturedValuesAndTokenIsSingleUse()
    {
        var state = new UiActionState();
        var original = new UiActionRequest("service", "service", "Остановка", StartService: false);
        state.RequestConfirmation(original, "Остановить?");
        var token = state.Pending!.Token;
        var laterUiValue = original with { StartService = true };
        Assert.True(state.TryConfirm(token, "service", out var captured));
        Assert.Equal(original, captured);
        Assert.NotEqual(laterUiValue, captured);
        Assert.True(state.IsBusy);
        Assert.Null(state.Pending);
        Assert.False(state.TryConfirm(token, "service", out var second));
        Assert.Null(second);
    }

    [Fact]
    public void CancellationInvalidatesConfirmationWithoutStartingWork()
    {
        var state = new UiActionState();
        state.RequestConfirmation(Request, "Подтвердите.", true);
        var token = state.Pending!.Token;
        Assert.True(state.CancelConfirmation());
        Assert.False(state.CancelConfirmation());
        Assert.Equal(UiActionPhase.Info, state.Current.Phase);
        Assert.Contains("отменена", state.Current.Message);
        Assert.False(state.TryConfirm(token, Request.Page, out _));
        Assert.False(state.IsBusy);
        Assert.True(state.TryBegin(Request));
    }

    [Fact]
    public void ReplacedConfirmationRejectsOldToken()
    {
        var state = new UiActionState();
        state.RequestConfirmation(Request, "Первое.");
        var oldToken = state.Pending!.Token;
        state.RequestConfirmation(Request with { Argument = "198.51.100.20" }, "Второе.");
        Assert.NotEqual(oldToken, state.Pending!.Token);
        Assert.False(state.TryConfirm(oldToken, Request.Page, out _));
        Assert.True(state.TryConfirm(state.Pending.Token, Request.Page, out var captured));
        Assert.Equal("198.51.100.20", captured!.Argument);
    }

    [Fact]
    public void ReplacedCrossPageConfirmationDoesNotLeaveStaleDangerPrompt()
    {
        var state = new UiActionState();
        state.RequestConfirmation(new("recovery", "force", "Force"), "Confirm", true);
        state.RequestConfirmation(Request, "Новое действие.");
        Assert.Equal(UiActionPhase.Info, state.ForPage("recovery").Phase);
        Assert.Contains("отменено", state.ForPage("recovery").Message);
        Assert.Equal(Request, state.Pending!.Request);
    }

    [Fact]
    public void NavigateCancelsOnlyWhenPageChanges()
    {
        var state = new UiActionState();
        state.RequestConfirmation(Request, "Подтвердите.");
        var token = state.Pending!.Token;
        Assert.False(state.Navigate("whitelist"));
        Assert.NotNull(state.Pending);
        Assert.True(state.Navigate("home"));
        Assert.Null(state.Pending);
        Assert.False(state.TryConfirm(token, "whitelist", out _));
    }

    [Fact]
    public void ConfirmOnDifferentPageFailsClosedAndInvalidatesRequest()
    {
        var state = new UiActionState();
        state.RequestConfirmation(Request, "Подтвердите.");
        var token = state.Pending!.Token;
        Assert.False(state.TryConfirm(token, "recovery", out _));
        Assert.Null(state.Pending);
        Assert.False(state.TryConfirm(token, "whitelist", out _));
        Assert.False(state.IsBusy);
    }

    [Fact]
    public void UnknownTokenDoesNotConsumeCurrentConfirmation()
    {
        var state = new UiActionState();
        state.RequestConfirmation(Request, "Подтвердите.");
        var pending = state.Pending;
        Assert.False(state.TryConfirm(Guid.NewGuid(), Request.Page, out _));
        Assert.Equal(pending, state.Pending);
    }

    [Fact]
    public void BusyGuardPreservesActualCurrentOperation()
    {
        var state = new UiActionState();
        Assert.True(state.TryBegin(Request));
        Assert.False(state.TryBegin(Request));
        Assert.False(state.RequestConfirmation(new("recovery", "force", "Force"), "Confirm", true));
        Assert.False(state.Report(UiActionPhase.Info, "Other", "Other", "home"));
        Assert.Null(state.Pending);
        Assert.Equal("add-white", state.Current.Action);
        Assert.True(state.Progress("Запись конфигурации…"));
        Assert.Equal("Запись конфигурации…", state.Current.Message);
    }

    [Theory]
    [InlineData(UiActionPhase.Success)]
    [InlineData(UiActionPhase.Info)]
    [InlineData(UiActionPhase.Warning)]
    [InlineData(UiActionPhase.Error)]
    public void CompletionReleasesBusyGuardAndRetainsPageResult(UiActionPhase phase)
    {
        var state = new UiActionState();
        state.TryBegin(Request);
        Assert.True(state.Complete(phase, "Результат."));
        Assert.False(state.IsBusy);
        Assert.Equal(phase, state.ForPage(Request.Page).Phase);
        Assert.Equal("Результат.", state.ForPage(Request.Page).Message);
        Assert.False(state.Complete(UiActionPhase.Success, "Late result"));
        Assert.False(state.Progress("Late progress"));
        Assert.True(state.TryBegin(new("check", "refresh", "Проверка")));
        Assert.Equal(phase, state.ForPage(Request.Page).Phase);
    }

    [Theory]
    [InlineData(UiActionPhase.Idle)]
    [InlineData(UiActionPhase.Working)]
    public void CompletionRequiresAnActualResult(UiActionPhase phase)
    {
        var state = new UiActionState();
        state.TryBegin(Request);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.Complete(phase, "Invalid"));
        Assert.True(state.IsBusy);
    }

    [Fact]
    public void ReportCannotPretendAnOperationStartedOrReplacePendingConfirmation()
    {
        var state = new UiActionState();
        Assert.Throws<ArgumentOutOfRangeException>(() => state.Report(UiActionPhase.Working, "Start", "Invalid", "home"));
        Assert.True(state.Report(UiActionPhase.Warning, "Проверка", "Нет выбранной строки.", "whitelist"));
        state.RequestConfirmation(Request, "Подтвердите.");
        Assert.False(state.Report(UiActionPhase.Success, "Other", "Other", "home"));
        Assert.NotNull(state.Pending);
    }

    [Theory]
    [InlineData(UiActionPhase.Idle, "—", "#92ADB7")]
    [InlineData(UiActionPhase.Info, "—", "#92ADB7")]
    [InlineData(UiActionPhase.Working, "⟳", "#4BCBDD")]
    [InlineData(UiActionPhase.Success, "✓", "#39E78C")]
    [InlineData(UiActionPhase.Warning, "⚠", "#EABA60")]
    [InlineData(UiActionPhase.Error, "✕", "#D77780")]
    public void ActionStatesUseConsistentSemanticVocabulary(UiActionPhase phase, string symbol, string color)
    {
        var status = new ActionStatus(phase, "Title", "Message");
        Assert.Equal(symbol, status.Symbol);
        Assert.Equal(color, status.Color);
    }
}

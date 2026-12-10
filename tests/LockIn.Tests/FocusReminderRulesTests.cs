using LockIn.Desktop.Tracking;

namespace LockIn.Tests;

public sealed class FocusReminderRulesTests
{
    [Fact]
    public void AllowedCategoryAndIndividualExceptionBothPreventReminders()
    {
        var rules = new FocusReminderRules(onlySelected: true, ["Calculator"], ["Studiranje"]);

        Assert.False(rules.Observe("word", "STUDIRANJE"));
        Assert.False(rules.Observe("calculator", null));
        Assert.True(rules.Observe("steam", "Gaming"));
        Assert.False(rules.Observe("STEAM", "Gaming"));
        Assert.True(rules.Observe("other", null));
    }

    [Fact]
    public void DistractingAppPromptsAgainOnlyAfterLeavingIt()
    {
        var rules = new FocusReminderRules(onlySelected: false, ["Discord"], []);

        Assert.False(rules.Observe(null, null));
        Assert.False(rules.Observe("word", "Studiranje"));
        Assert.True(rules.Observe("discord", "Communication"));
        Assert.False(rules.Observe("DISCORD", "Communication"));
        Assert.False(rules.Observe("word", "Studiranje"));
        Assert.True(rules.Observe("discord", "Communication"));
    }
}

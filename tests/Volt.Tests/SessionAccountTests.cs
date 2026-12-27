using System.Security.Principal;
using Volt.Windows;

namespace Volt.Tests;

public class SessionAccountTests
{
    private static readonly SecurityIdentifier Anna = new("S-1-5-21-1-2-3-1001"), Parent = new("S-1-5-21-1-2-3-1002");

    [Fact]
    public void The_same_person_is_no_stranger() => Assert.False(SessionAccount.Differs(Anna, "anna", "PC", (_, _) => Anna));

    [Fact]
    public void The_password_of_somebody_else_makes_a_stranger() => Assert.True(SessionAccount.Differs(Parent, "anna", "PC", (_, _) => Anna));

    [Fact]
    public void Without_an_answer_nothing_is_claimed() => Assert.False(SessionAccount.Differs(Parent, "anna", "OFFICE", (_, _) => throw new IdentityNotMappedException()));

    [Fact]
    public void Tests_run_as_whoever_is_signed_in() => Assert.Null(SessionAccount.Stranger());
}

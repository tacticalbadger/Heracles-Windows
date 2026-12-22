using Heracles.Model;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// A field writes only what the person changed in it: what it showed when
/// the caret came is remembered, and an untouched field follows the store.
/// The Mac's FieldTextTests.swift.
/// </summary>
public sealed class FieldTextTests
{
    [Fact]
    public void AnUntouchedFieldWritesNothingWhenTheCaretLeaves()
    {
        var field = new FieldText("Garden plan");
        field.Focus();
        Assert.Null(field.Blur());
        Assert.Equal("Garden plan", field.Shown);
        Assert.Null(field.Began);
    }

    [Fact]
    public void AnUntouchedFieldFollowsTheStoreEvenWithTheCaretInIt()
    {
        var field = new FieldText("A's title");
        field.Focus();
        field.Stored("B's title");
        Assert.Equal("B's title", field.Shown);
        Assert.Null(field.Blur());
        Assert.Equal("B's title", field.Shown);
    }

    [Fact]
    public void AFieldWithNoCaretFollowsTheStore()
    {
        var field = new FieldText("Garden plan");
        field.Stored("Garden plans");
        Assert.Equal("Garden plans", field.Shown);
        Assert.Null(field.Blur());
    }

    [Fact]
    public void WhatThePersonTypedIsWritten()
    {
        var field = new FieldText("Garden plan");
        field.Focus();
        field.Type("Garden plan for May");
        Assert.Equal("Garden plan for May", field.Blur());
        Assert.Equal("Garden plan for May", field.Shown);
    }

    [Fact]
    public void WhatThePersonTypedIsKeptWhenTheStoreChanges()
    {
        var field = new FieldText("Garden plan");
        field.Focus();
        field.Type("Garden plan for May");
        field.Stored("Vegetable garden");
        Assert.Equal("Garden plan for May", field.Shown);
        Assert.Equal("Garden plan for May", field.Blur());
    }

    [Fact]
    public void TypingBackToWhatItWasWritesNothing()
    {
        var field = new FieldText("Garden plan");
        field.Focus();
        field.Type("Garden pla");
        field.Type("Garden plan");
        Assert.Null(field.Blur());
    }

    [Fact]
    public void AfterWritingTheFieldBeginsAgainFromWhatItWrote()
    {
        var field = new FieldText("Shed");
        field.Focus();
        field.Type("Shed roof");
        Assert.Equal("Shed roof", field.Write());
        Assert.Equal("Shed roof", field.Began);
        // Nothing typed since: nothing more to write, now or as the caret leaves.
        Assert.Null(field.Write());
        // The store now holds what was written, and then changes elsewhere:
        // the field, untouched since, follows it.
        field.Stored("Shed roof felt");
        Assert.Equal("Shed roof felt", field.Shown);
        Assert.Null(field.Blur());
    }

    [Fact]
    public void AFieldThatWroteNothingShowsWhatTheStoreHolds()
    {
        var field = new FieldText("Garden plan");
        field.Focus();
        field.Type("Garden plans");
        field.Stored("Vegetable garden");
        field.Type("Garden plan");
        Assert.Null(field.Blur());
        Assert.Equal("Vegetable garden", field.Shown);
    }

    [Fact]
    public void AWriteThatDidNotTakeIsTriedAgainWhenTheCaretLeaves()
    {
        var field = new FieldText("Shed");
        field.Focus();
        field.Type("Shed roof");
        Assert.Equal("Shed roof", field.Write());
        // The store never came to hold it: the write failed.
        Assert.Equal("Shed roof", field.Blur());
        // Still not held: tried again the next time the caret leaves.
        field.Focus();
        Assert.Equal("Shed roof", field.Blur());
    }

    [Fact]
    public void AWriteTheStoreTookIsNotWrittenAgain()
    {
        var field = new FieldText("Shed");
        field.Focus();
        field.Type("Shed roof");
        Assert.Equal("Shed roof", field.Write());
        field.Stored("Shed roof");
        Assert.Null(field.Blur());
        Assert.Equal("Shed roof", field.Shown);
    }

    [Fact]
    public void TypingBeforeTheFieldIsToldOfTheCaretIsStillWritten()
    {
        var field = new FieldText("Shed");
        field.Type("Shed door");
        Assert.Equal("Shed door", field.Blur());
    }

    [Theory]
    [InlineData("Shed")]
    [InlineData("Shed", "Shed door")]
    [InlineData("Shed", "She", "Shed")]
    [InlineData("", "Plan")]
    [InlineData("Plan", "")]
    public void WhenTheStoreStaysAsItWasTheFieldWritesWhatItWroteBefore(string stored, params string[] typed)
    {
        // The old rule: write when the text differs from what is stored.
        var field = new FieldText(stored);
        field.Focus();
        foreach (var text in typed) field.Type(text);
        var shown = field.Shown;
        Assert.Equal(shown != stored ? shown : null, field.Blur());
    }
}

// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using Microsoft.CodeAnalysis.CSharp;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>Methods InitializeComponent may call (the project's own helpers).</summary>
public static class Helpers
{
    public static string Caption(string text, int repeat = 2, string separator = "") => string.Join(separator, Enumerable.Repeat(text, repeat));

    public static string Pick(string text) => "one:" + text;

    public static string Pick(string text, int count = 5) => "two:" + text + count;
}

public sealed class EvaluatorTests
{
    private sealed class Scope : IEvaluationScope
    {
        public TypeResolver Types { get; } = new([typeof(Helpers).Assembly]);

        public object Root { get; } = new();

        public bool TryGetVariable(string name, out object? value)
        {
            value = null;
            return false;
        }
    }

    private static object? Evaluate(string code) => new ExpressionEvaluator(new Scope()).Evaluate(SyntaxFactory.ParseExpression(code));

    /// <summary>optional parameters left out take their defaults; an overload that takes exactly the arguments wins.</summary>
    [Fact]
    public void AMethodsOptionalParameters_TakeTheirDefaults()
    {
        Assert.Equal("abab", Evaluate("WinFormsNT.Designer.Serialization.Tests.Helpers.Caption(\"ab\")"));
        Assert.Equal("ab-ab-ab", Evaluate("WinFormsNT.Designer.Serialization.Tests.Helpers.Caption(\"ab\", 3, \"-\")"));
        Assert.Equal("one:x", Evaluate("WinFormsNT.Designer.Serialization.Tests.Helpers.Pick(\"x\")"));
        Assert.Equal("two:x7", Evaluate("WinFormsNT.Designer.Serialization.Tests.Helpers.Pick(\"x\", 7)"));
    }
}

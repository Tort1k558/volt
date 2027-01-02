using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.ViewModels;
using Xunit;

namespace Volt.Tests;

/// <summary>A new limit came with one change and the page that names them with another: together they showed a bare key.</summary>
public class LimitWordsTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void Every_limit_has_its_words_everywhere(string language)
    {
        var texts = Localizer.Load(language);
        foreach (var limit in Enum.GetValues<Limiter>())
        {
            string key = new StutterPanel(StutterReport.Empty, [], new(new Dictionary<Limiter, double>(), 60, limit), []).LimitKey;
            foreach (string name in new[] { "play.faster." + key, $"oc.weak.limit.{key}.title", $"oc.weak.limit.{key}.detail", "oc.limiter." + limit }) Assert.True(texts.ContainsKey(name), $"{language}: {name}");
        }
    }
}

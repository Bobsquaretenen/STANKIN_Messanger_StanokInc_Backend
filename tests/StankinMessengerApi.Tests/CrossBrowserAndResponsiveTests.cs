using System.Net;
using System.Text.RegularExpressions;
using StankinMessengerApi.Tests.Infrastructure;

namespace StankinMessengerApi.Tests;

/// <summary>
/// Категория 4: Кроссбраузерная совместимость, адаптивность, целостность ассетов и регрессионная проверка UI-правок.
/// </summary>
[Collection("MessengerSuite")]
[Trait("Category", "CrossBrowser")]
public sealed class CrossBrowserAndResponsiveTests
{
    private readonly TestWebAppFactory _factory;

    private static readonly string[] AllHtmlPages =
    {
        "/index.html",
        "/loginToAccountG.html",
        "/chatT.html",
        "/chatS.html",
        "/call.html",
        "/adminPan.html"
    };

    public CrossBrowserAndResponsiveTests(TestWebAppFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/index.html")]
    [InlineData("/loginToAccountG.html")]
    [InlineData("/chatT.html")]
    [InlineData("/chatS.html")]
    [InlineData("/call.html")]
    [InlineData("/adminPan.html")]
    public async Task AllHtmlPages_ServedWithUtf8ViewportNoStoreAndZeroBrokenAssets(string pagePath)
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync(pagePath);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.True(res.Headers.CacheControl?.NoStore == true, $"{pagePath} должен отдаваться с Cache-Control: no-store");

        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("charset=\"UTF-8\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name=\"viewport\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("width=device-width", html, StringComparison.OrdinalIgnoreCase);

        // Проверяем все локальные ссылки <link href>, <script src>, <img src> на отсутствие 404
        var assetMatches = Regex.Matches(html, @"(?:href|src)=""([^""]+)""", RegexOptions.IgnoreCase);
        foreach (Match m in assetMatches)
        {
            var url = m.Groups[1].Value.Trim();
            if (string.IsNullOrEmpty(url) || url.StartsWith("http") || url.StartsWith("#") || url.StartsWith("mailto:") || url.StartsWith("data:"))
                continue;

            var normalized = url.StartsWith('/') ? url : "/" + url;
            var assetRes = await client.GetAsync(normalized);
            Assert.True(assetRes.StatusCode == HttpStatusCode.OK,
                $"Сломанный ассет '{url}' на странице {pagePath}: HTTP {(int)assetRes.StatusCode}");
        }
    }

    [Fact]
    public async Task CssAndResponsiveRules_VerifyAllUiFixesAndBreakpoints()
    {
        using var client = _factory.CreateClient();
        var appCss = await client.GetStringAsync("/css/app.css");
        var tailwindCss = await client.GetStringAsync("/css/tailwind.css");

        // 1. Адаптивные медиа-запросы для мобильных и планшетов
        Assert.Contains("@media (max-width: 768px)", appCss);
        Assert.Contains("max-md", tailwindCss);

        // 2. Видеопоток камеры не обрезается по краям (object-fit: contain)
        Assert.Matches(@"\.call-tile\s+video\s*\{[^}]*object-fit:\s*contain", appCss);

        // 3. Три состояния качества соединения (good = зелёный, poor = жёлтый, offline = красный)
        Assert.Contains(".ws-dot.good", appCss);
        Assert.Contains(".ws-dot.poor", appCss);
        Assert.Contains(".ws-dot.offline", appCss);

        // 4. Полноэкранный режим демонстрации экрана (стандартный + CSS фоллбэк)
        Assert.Contains(".screen-share-overlay.is-fullscreen", appCss);
        Assert.Contains(".call-tile.is-fullscreen", appCss);
        Assert.Contains(":fullscreen", appCss);

        // 5. Явное позиционирование кнопок лайтбокса и отдельное меню реакций
        Assert.Contains(".lightbox-toolbar", appCss);
        Assert.Contains(".lightbox-close-btn", appCss);
        Assert.Contains(".reactions-popover", appCss);

        // 6. Полновысотный layout админ-панели и неперекрывающий логотип СТАНКИН
        Assert.Contains(".admin-body", appCss);
        Assert.Contains(".admin-shell", appCss);
        Assert.Contains(".admin-sidebar", appCss);
        Assert.Contains(".admin-recent-list", appCss);
        Assert.Contains(".stankin-corner-logo", appCss);
    }

    [Fact]
    public async Task UiRegression_RemovedObsoleteControls_AndCrossBrowserJsFallbacksPresent()
    {
        using var client = _factory.CreateClient();

        // Требование №2: кнопка голосового вызова удалена из шапки чатов
        var chatTHtml = await client.GetStringAsync("/chatT.html");
        var chatSHtml = await client.GetStringAsync("/chatS.html");
        Assert.DoesNotContain("id=\"audioCallBtn\"", chatTHtml);
        Assert.DoesNotContain("id=\"audioCallBtn\"", chatSHtml);
        Assert.Contains("id=\"activeCallBanner\"", chatTHtml);
        Assert.Contains("id=\"activeCallBanner\"", chatSHtml);

        // Требования №5, №6, №10: в call.html нет «Завершить для всех» и бейджа «Видеозвонок», но есть кнопка «На весь экран»
        var callHtml = await client.GetStringAsync("/call.html");
        Assert.DoesNotContain("id=\"endForAllBtn\"", callHtml);
        Assert.DoesNotContain("id=\"callModeBadge\"", callHtml);
        Assert.Contains("id=\"fullscreenShareBtn\"", callHtml);

        // Требование №11: в adminPan.html нет нескомпилированного класса h-[calc(100vh-74px)]
        var adminHtml = await client.GetStringAsync("/adminPan.html");
        Assert.DoesNotContain("h-[calc(100vh-74px)]", adminHtml);
        Assert.Contains("admin-shell", adminHtml);
        Assert.Contains("admin-sidebar", adminHtml);

        // Кроссбраузерные фоллбэки в JS (Chrome/Edge/Firefox/Safari)
        var sharedJs = await client.GetStringAsync("/js/shared.js");
        Assert.Contains("audio/webm;codecs=opus", sharedJs);
        Assert.Contains("audio/ogg;codecs=opus", sharedJs);
        Assert.Contains("audio/mp4", sharedJs);
        Assert.Contains("downloadAttachment", sharedJs);
        Assert.Contains("openReactionsPopover", sharedJs);

        var videoCallJs = await client.GetStringAsync("/js/videoCall.js");
        Assert.Contains("webkitRequestFullscreen", videoCallJs);
        Assert.Contains("webkitExitFullscreen", videoCallJs);
        Assert.Contains("stun:stun.l.google.com:19302", videoCallJs);

        var wsClientJs = await client.GetStringAsync("/js/wsClient.js");
        Assert.Contains("applyConnectionDot", wsClientJs);
        Assert.Contains("navigator.onLine", wsClientJs);
    }
}

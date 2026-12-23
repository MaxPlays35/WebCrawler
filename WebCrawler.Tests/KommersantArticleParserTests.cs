using AngleSharp.Html.Parser;
using WebCrawler.Crawlers;
using Xunit;

namespace WebCrawler.Tests;

public sealed class KommersantArticleParserTests
{
    [Fact]
    public void ExtractsArticleParagraphsAndLeavesRawHtmlIntact()
    {
        using var page = new HtmlParser().ParseDocument("""
            <meta name="description" content="Описание">
            <h1 class="doc-title-block__title"> Заголовок </h1>
            <div class="doc-subtitle">Подзаголовок</div>
            <div class="article_text_wrapper js-article">
              <div class="doc-text-block__paragraph"> Первый <a href="/">абзац</a>. </div>
              <figure><div class="doc-text-block__paragraph">Подпись</div></figure>
              <div class="highlighted-text-block__text">Выделенная цитата.</div>
              <div class="doc-content__related-block">Читать далее</div>
              <div class="doc-text-block__paragraph">Второй<script>ad()</script>абзац.</div>
              <div class="doc-widget-author">Автор</div>
            </div>
            <div class="doc-text-block__paragraph">Чужая новость</div>
            """);

        var article = KommersantArticleParser.Parse(page);

        Assert.Equal("Заголовок", article.Header);
        Assert.Equal("Подзаголовок", article.About);
        Assert.Equal("Первый абзац. Выделенная цитата. Второй абзац.", article.Content);
        Assert.NotNull(page.QuerySelector(".article_text_wrapper script"));
    }

    [Fact]
    public void FallsBackToMetadataForNewsWithoutASubtitle()
    {
        using var page = new HtmlParser().ParseDocument("""
            <meta property="og:title" content="Новость">
            <meta property="og:description" content="Подробнее на сайте">
            <meta name="description" content="Описание">
            <div class="article_text_wrapper"><div class="doc-text-block__paragraph">Текст</div></div>
            """);

        Assert.Equal(("Новость", "Описание", "Текст"), KommersantArticleParser.Parse(page));
    }

    [Theory]
    [InlineData("<h1 class='doc-title-block__title'>Без текста</h1>")]
    [InlineData("<h1 class='doc-title-block__title'>Фото</h1><div class='article_text_wrapper'><img></div>")]
    [InlineData("<div class='article_text_wrapper'><div class='doc-text-block__paragraph'>Текст</div></div>")]
    public void RejectsIncompleteArticles(string html)
    {
        using var page = new HtmlParser().ParseDocument(html);
        Assert.Throws<InvalidOperationException>(() => KommersantArticleParser.Parse(page));
    }
}

using AngleSharp.Html.Parser;
using WebCrawler.Crawlers;
using Xunit;

namespace WebCrawler.Tests;

public sealed class MaritimeArticleParserTests
{
    [Fact]
    public void KorabelKeepsPlainTextAndQuotesButExcludesAdsAndCaptions()
    {
        using var page = new HtmlParser().ParseDocument("""
            <meta name="Description" content="Сводка">
            <h1 class="title_h1" itemprop="headline">Новый&nbsp;порт</h1>
            <div id="news_text" itemprop="articleBody">
              <div class="row"><span class="txt big">Открытие.</span></div>
              <div class="row"><span class="txt big"><p>Первый <a>рейс</a>.</p><figure>
                <img><figcaption>Фото</figcaption></figure><script>ad()</script>
                <div class="noPrint">Баннер</div><blockquote><p>Цитата.</p></blockquote>
                <div class="mobile_view_block">Реклама</div></span></div>
            </div><p>Комментарии</p>
            """);

        Assert.Equal(("Новый порт", "Сводка", "Открытие. Первый рейс. Цитата."), MaritimeArticleParser.Parse(page));
        Assert.NotNull(page.QuerySelector("#news_text figure"));
        Assert.NotNull(page.QuerySelector("#news_text script"));
    }

    [Fact]
    public void PortNewsReadsOnlyTheArticleAndPreservesInlinePunctuation()
    {
        using var page = new HtmlParser().ParseDocument("""
            <meta property="og:description" content=" Обзор ">
            <article><h1 itemprop="headline">Суда</h1>
            <div class="rtf" itemprop="articleBody">
              <p><em>Итоги.</em></p><div class="figure">Фото</div>
              <p>План <a>завода</a>.</p><p>Раз<br>два.</p>
            </div><related><p>Читайте по теме</p></related></article>
            """);

        Assert.Equal(("Суда", "Обзор", "Итоги. План завода. Раз два."), MaritimeArticleParser.Parse(page));
    }

    [Theory]
    [InlineData("<h1 itemprop='headline'>Ошибка</h1>")]
    [InlineData("<meta property='og:title' content='Фото'><div itemprop='articleBody'><figure>Фото</figure></div>")]
    [InlineData("<div itemprop='articleBody'>Текст</div>")]
    public void RejectsIncompleteArticles(string html)
    {
        using var page = new HtmlParser().ParseDocument(html);
        Assert.Throws<InvalidOperationException>(() => MaritimeArticleParser.Parse(page));
    }
}

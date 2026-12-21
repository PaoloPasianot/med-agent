using MedAgent.Core.Browser;

namespace MedAgent.Core.Tests;

/// <summary>La casella del browser (FR-326): che cosa apre, che cosa cerca, che cosa non fa uscire dal PC.</summary>
[TestClass]
public sealed class WebSearchTests
{
    [TestMethod]
    [DataRow("www.sito.it", "https://www.sito.it/")]
    [DataRow("  sito.it/esami?anno=2026 ", "https://sito.it/esami?anno=2026")]
    [DataRow("https://portale.sanita.it/a", "https://portale.sanita.it/a")]
    [DataRow("www.sito.it/foglio.pdf", "https://www.sito.it/foglio.pdf")]
    [DataRow("localhost:8080/pagina", "https://localhost:8080/pagina")]
    [DataRow("http://127.0.0.1:9000/", "http://127.0.0.1:9000/")]
    [Description("FR-326: un indirizzo si apre così com'è, anche senza https.")]
    public void Apre_gli_indirizzi(string text, string address) =>
        Assert.AreEqual(new AddressEntry(new Uri(address), ""), WebSearch.Resolve(text, "Google"));

    [TestMethod]
    [DataRow("ipertensione", "https://duckduckgo.com/?q=ipertensione")]
    [DataRow("linee guida ipertensione 2026", "https://duckduckgo.com/?q=linee%20guida%20ipertensione%202026")]
    [DataRow("hba1c > 6,5 & diabete?", "https://duckduckgo.com/?q=hba1c%20%3E%206%2C5%20%26%20diabete%3F")]
    [DataRow("creatinina 1.2", "https://duckduckgo.com/?q=creatinina%201.2")]
    [DataRow("1.5", "https://duckduckgo.com/?q=1.5")]
    [DataRow("ipertensione.", "https://duckduckgo.com/?q=ipertensione.")]
    [DataRow("che cos'è www.sito.it", "https://duckduckgo.com/?q=che%20cos%27%C3%A8%20www.sito.it")]
    [Description("FR-326: le parole si cercano, scritte per intero nella domanda al motore.")]
    public void Cerca_le_parole(string text, string address) =>
        Assert.AreEqual(address, WebSearch.Resolve(text, WebSearch.DefaultEngine).Address!.AbsoluteUri);

    [TestMethod]
    [DataRow(@"C:\Users\medico\Rossi Mario.pdf", "file del PC")]
    [DataRow(@"\\server\referti\rossi.pdf", "file del PC")]
    [DataRow("file:///C:/referti/rossi.pdf", "file del PC")]
    [DataRow("Rossi_Mario_emocromo.pdf", "file del PC")]
    [DataRow("esami di Rossi Mario.docx", "file del PC")]
    [DataRow("RSSMRA60A01H501X", "codice fiscale")]
    [DataRow("esenzione rssmra60a01h501x", "codice fiscale")]
    [DataRow("RSSMRA60A01H50MX", "codice fiscale")]
    [DataRow("http://www.sito.it", "https")]
    [DataRow("javascript://sito.it/x", "https")]
    [DataRow("about:blank", "https")]
    [Description("FR-326: un file, un codice fiscale e un indirizzo non sicuro non diventano una ricerca, e il medico legge perché.")]
    public void Non_cerca_quello_che_non_deve_uscire(string text, string reason)
    {
        var entry = WebSearch.Resolve(text, "Google");
        Assert.IsNull(entry.Address);
        StringAssert.Contains(entry.Refusal, reason);
    }

    [TestMethod]
    [Description("FR-326: un testo lungo incollato per sbaglio non esce; una casella vuota non dice niente; un motore che non c'è vale quello di partenza.")]
    public void Testi_lunghi_e_motori()
    {
        StringAssert.Contains(WebSearch.Resolve(string.Join(' ', Enumerable.Repeat("referto", 40)), "Google").Refusal, "troppo lungo");
        Assert.AreEqual(new AddressEntry(null, ""), WebSearch.Resolve("  ", "Google"));
        StringAssert.StartsWith(WebSearch.Resolve("tosse", "google").Address!.AbsoluteUri, "https://www.google.com/search?q=");
        StringAssert.StartsWith(WebSearch.Resolve("tosse", "Bing").Address!.AbsoluteUri, "https://www.bing.com/search?q=");
        StringAssert.StartsWith(WebSearch.Resolve("tosse", "Altavista").Address!.AbsoluteUri, "https://duckduckgo.com/");
        CollectionAssert.AreEqual((string[])["DuckDuckGo", "Google", "Bing"], WebSearch.Engines.ToArray());
    }
}

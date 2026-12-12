using LibGit2Sharp;
using ZiapStudio.Core.Git;
using ZiapStudio.Services.Authentication;

namespace ZiapStudio.Services.Git;

/// <summary>
/// Traduce qualsiasi errore di un'operazione Git in un messaggio per l'utente. I pulsanti dell'interfaccia sono
/// gestori asincroni senza rete di sicurezza: un'eccezione che arriva fin lì chiude l'applicazione.
/// </summary>
public static class GitErrorMessages
{
    public static string Describe(Exception exception) => exception switch
    {
        GitOperationException or GitAccessDeniedException => exception.Message,
        AuthenticationException => "La sessione myZenkai non è valida o è scaduta. Esci e accedi di nuovo.",
        OperationCanceledException =>
            "L'operazione ha impiegato troppo tempo o è stata interrotta. Controlla la connessione e riprova.",
        HttpRequestException => "Impossibile raggiungere il server. Controlla la connessione a internet e riprova.",
        LockedFileException =>
            "Un altro programma sta usando Git su questo progetto. Chiudilo e riprova.",
        LibGit2SharpException => "Operazione Git non riuscita. Riprova o controlla la connessione. " + Detail(exception),
        UnauthorizedAccessException or IOException =>
            "Windows non ha permesso di leggere o scrivere i file del progetto (file in uso o permessi). " + Detail(exception),
        _ => $"Errore imprevisto ({exception.GetType().Name}). Riprova; se si ripete avvisa Zenkaiverse. " + Detail(exception),
    };

    private static string Detail(Exception exception)
    {
        var text = exception.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length == 0 ? string.Empty : "Dettaglio: " + (text.Length > 160 ? text[..160] + "…" : text);
    }
}

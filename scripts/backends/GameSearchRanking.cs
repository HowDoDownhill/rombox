using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

// Puts search results in the order a player expects. The request server gives them by popularity
// alone and also matches words in a game's description, so an unrelated hit can come out on top.
// Here the name decides first, then how well known the game is, then whether GillCube can play it.
public static class GameSearchRanking
{
    // How well a name answers the search. A well-known game can still pass an obscure exact match:
    // "chrono" means Chrono Trigger more often than the small games called Chrono.
    private const double ExactName = 3.0;
    private const double NameStartsWithSearch = 2.5;
    private const double NameContainsSearch = 2.0;
    private const double Initials = 2.0;
    private const double NameHasEveryWord = 1.6;
    private const double NoNameMatch = 0.0;

    // IGDB also finds a game by its other names, which the server doesn't pass on. Those stay in the
    // list, and their popularity counts for less.
    private const double OtherNamePopularityShare = 0.4;
    private const double PlayableBonus = 0.5;
    private const double CannotRequestPenalty = 1.0;
    private const double NoCoverPenalty = 0.5;

    private static readonly Dictionary<string, string> RomanNumerals = new Dictionary<string, string>
    {
        { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" },
        { "xi", "11" }, { "xii", "12" }, { "xiii", "13" }, { "xiv", "14" }, { "xv", "15" }, { "xvi", "16" }
    };

    public static bool MatchesName(string search, string title) => NameScore(search, title) > NoNameMatch;

    public static List<RequestableGame> Order(string search, IEnumerable<RequestableGame> games, Func<RequestableGame, bool> canPlay, Func<RequestableGame, bool> canRequest)
    {
        return games.Select(game => (Game: game, Score: Score(search, game, canPlay(game), canRequest(game))))
            .OrderByDescending(entry => entry.Score)
            .Select(entry => entry.Game)
            .ToList();
    }

    private static double Score(string search, RequestableGame game, bool canPlay, bool canRequest)
    {
        double name = NameScore(search, game.Title);
        double popularity = Math.Log10(1 + Math.Max(0, game.Popularity));
        double score = name + (name > NoNameMatch ? popularity : popularity * OtherNamePopularityShare);
        if (canPlay) score += PlayableBonus;
        else if (!canRequest) score -= CannotRequestPenalty;
        if (string.IsNullOrEmpty(game.CoverUrl)) score -= NoCoverPenalty;
        return score;
    }

    private static double NameScore(string search, string title)
    {
        List<string> wanted = Words(search);
        List<string> words = Words(title);

        if (wanted.Count == 0 || words.Count == 0)
        {
            return NoNameMatch;
        }

        string wantedText = string.Join(" ", wanted);
        string titleText = string.Join(" ", words);
        string wantedJoined = string.Concat(wanted);
        string titleJoined = string.Concat(words);

        // Joined forms let "starfox" find Star Fox, and "mega man" find Megaman.
        if (titleJoined == wantedJoined) return ExactName;
        if (titleText.StartsWith(wantedText, StringComparison.Ordinal) || titleJoined.StartsWith(wantedJoined, StringComparison.Ordinal)) return NameStartsWithSearch;
        if ((" " + titleText).Contains(" " + wantedText, StringComparison.Ordinal)) return NameContainsSearch;

        // "gta" or "gta 5": the first word is the initials of the name.
        if (wanted[0].Length >= 3 && words.Count >= wanted[0].Length
            && string.Concat(words.Take(wanted[0].Length).Select(word => word[0])) == wanted[0]
            && wanted.Skip(1).All(word => HasWord(words, word)))
        {
            return Initials;
        }

        return wanted.All(word => HasWord(words, word)) ? NameHasEveryWord : NoNameMatch;
    }

    // Words count from their start, so a word still being typed already matches.
    private static bool HasWord(List<string> words, string wanted) => words.Any(word => word.StartsWith(wanted, StringComparison.Ordinal));

    // Lower case words without accents or punctuation, with Roman numerals as digits.
    private static List<string> Words(string text)
    {
        var plain = new StringBuilder();

        foreach (char character in (text ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark || character == '\'' || character == '\u2019') continue;
            plain.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }

        return plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => RomanNumerals.TryGetValue(word, out string digits) ? digits : word)
            .ToList();
    }
}

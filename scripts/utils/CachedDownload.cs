using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;

// A file GillCube keeps a copy of and asks for again now and then, such as the recomp catalog. The
// server's ETag is kept beside the copy, so asking for an unchanged file costs a few bytes, and the
// time of the last ask is kept in a .checked file so an unchanged copy keeps its own date.
public static class CachedDownload
{
    public enum Outcome
    {
        // The copy on disk was asked for recently, or the server said it hasn't changed.
        Unchanged,

        // A new copy was downloaded and replaced the old one.
        Replaced,

        // The download failed. The copy on disk, if any, stays.
        Failed
    }

    // Downloads url to filePath when the last ask was longer ago than maxAge, or when forced.
    // validate reads the downloaded file and throws when it is unusable, so a bad download never
    // replaces a good copy. optional is for a file many servers don't have, which is no error.
    public static async Task<Outcome> RefreshAsync(HttpClient client, string url, string filePath, TimeSpan maxAge, bool force, Action<string> validate, string logPrefix, bool optional = false)
    {
        string etagFilePath = Path.ChangeExtension(filePath, ".etag");
        string checkedFilePath = Path.ChangeExtension(filePath, ".checked");
        bool haveCopy = File.Exists(filePath);

        // A file the server doesn't have is asked for again after the same wait.
        if ((haveCopy || File.Exists(checkedFilePath)) && !force && DateTime.UtcNow - LastAsked(filePath, checkedFilePath) < maxAge)
        {
            return Outcome.Unchanged;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            string savedEtag = haveCopy && File.Exists(etagFilePath) ? File.ReadAllText(etagFilePath).Trim() : null;

            if (!string.IsNullOrEmpty(savedEtag) && EntityTagHeaderValue.TryParse(savedEtag, out var etag))
            {
                request.Headers.IfNoneMatch.Add(etag);
            }

            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

            if (response.StatusCode == HttpStatusCode.NotModified && haveCopy)
            {
                MarkAsked(checkedFilePath);
                return Outcome.Unchanged;
            }

            if (!response.IsSuccessStatusCode)
            {
                Report($"{logPrefix} {url} could not be downloaded: {(int)response.StatusCode} {response.ReasonPhrase}", optional);
                Directory.CreateDirectory(Path.GetDirectoryName(filePath));
                MarkAsked(checkedFilePath);
                return Outcome.Failed;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            string temporaryFilePath = filePath + ".download";

            await using (FileStream temporaryFile = File.Create(temporaryFilePath))
            {
                await response.Content.CopyToAsync(temporaryFile);
            }

            try
            {
                validate?.Invoke(temporaryFilePath);
            }

            catch
            {
                File.Delete(temporaryFilePath);

                if (optional)
                {
                    MarkAsked(checkedFilePath);
                }

                throw;
            }

            File.Move(temporaryFilePath, filePath, true);

            if (response.Headers.ETag != null)
            {
                File.WriteAllText(etagFilePath, response.Headers.ETag.ToString());
            }

            else if (File.Exists(etagFilePath))
            {
                File.Delete(etagFilePath);
            }

            MarkAsked(checkedFilePath);
            return Outcome.Replaced;
        }

        catch (Exception exception)
        {
            Report($"{logPrefix} {url} could not be downloaded: {exception.Message}", optional);
            return Outcome.Failed;
        }
    }

    private static void Report(string message, bool optional)
    {
        if (optional)
        {
            Godot.GD.Print(message);
        }

        else
        {
            Godot.GD.PrintErr(message);
        }
    }

    private static DateTime LastAsked(string filePath, string checkedFilePath)
    {
        return File.Exists(checkedFilePath) ? File.GetLastWriteTimeUtc(checkedFilePath) : File.GetLastWriteTimeUtc(filePath);
    }

    private static void MarkAsked(string checkedFilePath)
    {
        File.WriteAllText(checkedFilePath, "");
        File.SetLastWriteTimeUtc(checkedFilePath, DateTime.UtcNow);
    }
}

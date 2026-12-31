using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

// The Cover Wall background: a random pick of the library's covers that are already on disk.
public partial class MainSceneGameListHandler
{
    // Twice a cell of the wall, so the last step down to it stays sharp.
    private const int WallCoverWidth = 384;

    // How many covers have to arrive before a wall that isn't full is made again.
    private const int WallCoversToRefill = 8;

    // Fewer covers than this would show the same few games over and over. The wall keeps its blank cards.
    private const int FewestWallCovers = 8;

    private bool isFillingWall;
    private int coversOnWall;
    private int coversSinceWall;

    public async void ShowCoverWall(bool again = false)
    {
        if (!CoverWall.Showing || isFillingWall || (CoverWall.HasCovers && !again))
        {
            return;
        }

        isFillingWall = true;
        coversSinceWall = 0;

        int[] gameIds = appInstance.dataBus.gameCache.Values.SelectMany(games => games).Select(game => game.Id).Distinct().ToArray();
        List<Image> covers = await Task.Run(() => LoadWallCovers(gameIds));

        isFillingWall = false;
        coversOnWall = covers.Count;

        if (covers.Count >= FewestWallCovers)
        {
            CoverWall.Display(covers);
        }
    }

    private List<Image> LoadWallCovers(int[] gameIds)
    {
        var covers = new List<Image>();
        Random.Shared.Shuffle(gameIds);

        foreach (int gameId in gameIds)
        {
            if (covers.Count == CoverWall.MostCovers)
            {
                break;
            }

            if (ResolveExistingCoverPath(gameId) is not string coverPath || DecodeWallCover(coverPath) is not { } cover)
            {
                continue;
            }

            if (cover.GetWidth() > WallCoverWidth)
            {
                cover.Resize(WallCoverWidth, Math.Max(1, cover.GetHeight() * WallCoverWidth / cover.GetWidth()), Image.Interpolation.Bilinear);
            }

            covers.Add(cover);
        }

        return covers;
    }

    private static Image DecodeWallCover(string path)
    {
        try
        {
            return AsyncImageLoader.Decode(path);
        }
        catch (Exception exception)
        {
            GD.PrintErr($"Image decode failed for {path}: {exception.Message}");
            return null;
        }
    }

    // A new library has few covers at first, and more arrive as the player looks around.
    private void OnCoverForWallDownloaded(string assetType)
    {
        if (assetType is not ("box2d" or "box3d") || !CoverWall.Showing || coversOnWall >= CoverWall.MostCovers)
        {
            return;
        }

        coversSinceWall++;

        if (coversSinceWall >= WallCoversToRefill)
        {
            ShowCoverWall(again: true);
        }
    }
}

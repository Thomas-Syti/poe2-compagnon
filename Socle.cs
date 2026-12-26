// Pièces minimales écrites pour RitualHelper. Elles remplacent les gros modules de poe2pricer
// (textes, réglages, fenêtres d'Expedition, coffre, site d'échange, mises à jour...).
using OpenCvSharp;
using Poe2Pricer.Core.Market;

namespace Poe2Pricer.Core;

public static class Texts
{
    public static T Failure<T>(Func<string, T> make, string key, params object?[] args) where T : Exception =>
        make(args.Length == 0 ? key : $"{key} ({string.Join(", ", args)})");
}

// Ce que la lecture de la fenêtre a besoin de savoir en dehors de l'image.
public sealed record LookContext(Action<string> Log, Action<string, Mat>? Keep = null);

public abstract record Glance
{
    public sealed record Same : Glance;
    public sealed record Gone(string Why) : Glance;
    public sealed record Reread(IOpenWindow Next, bool ClearNow) : Glance;
    public static readonly Glance Unchanged = new Same();
}

public interface IOpenWindow
{
    Box? GlanceArea { get; }
    Box? FollowArea { get; }
    Glance Glance(Mat frame, LookContext context);
    Task<IOpenWindow?> FollowAsync(GameCapture.Frame frame, LookContext context);
    Task<Lecture> LabelAsync(GameCapture.Frame frame, LookContext context);
}

// Items : les objets visibles maintenant. Tous : aussi ceux qu'une infobulle cache un instant. Next : la fenêtre telle qu'elle est connue après cette lecture.
public sealed record Lecture(IOpenWindow Next, ItemMatch[] Items, ItemMatch[] Tous);

public sealed class Pipeline : IDisposable
{
    public FavoursLocator Locator { get; }
    public Recognizer Recognizer { get; }
    public OmenGroups Groups { get; }
    public RarityCorners Corners { get; }
    public OccluderDetector Occluders { get; }
    public SelectionDetector Selection { get; }
    public TitleReader Titles { get; }

    public Pipeline(string catalog, string ui)
    {
        Locator = new FavoursLocator(ui);
        Recognizer = new Recognizer(catalog, useLearnedReferences: true);
        Groups = new OmenGroups(Recognizer.Catalog);
        Corners = new RarityCorners(ui, Recognizer.Catalog);
        Occluders = new OccluderDetector(ui);
        Selection = new SelectionDetector(ui);
        Titles = new TitleReader();
    }

    public Recognition Scan(Mat frame, FavoursGrid grid) =>
        Corners.Unmask(frame, Groups.MarkGreyed(frame, Recognizer.Recognize(frame, grid)));

    public void Dispose()
    {
        Locator.Dispose();
        Occluders.Dispose();
        Selection.Dispose();
    }
}

// OpenCV n'ouvre ni les chemins très longs ni certains accents : Windows lit, OpenCV décode.
public static class Images
{
    public static Mat Lire(string fichier, ImreadModes mode = ImreadModes.Color) =>
        File.Exists(fichier) ? Cv2.ImDecode(File.ReadAllBytes(fichier), mode) : new Mat();
}

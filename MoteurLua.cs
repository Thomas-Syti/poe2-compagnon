using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Compagnon;

// Fait tourner les formules (dossier « moteur ») sans fenêtre, dans un second exemplaire discret du
// Compagnon : une panne de calcul ne touche ainsi ni l'affichage ni le jeu. Le Compagnon lui parle
// par sa porte locale (Calculs.cs).
public static unsafe class MoteurLua
{
    public static string Dossier => Path.Combine(AppContext.BaseDirectory, "moteur");
    private static readonly Stopwatch horloge = Stopwatch.StartNew();
    private static readonly ConcurrentQueue<(int Tache, string Genre, object?[] Valeurs)> arrivees = new();
    private static readonly ConcurrentDictionary<int, byte> taches = new();
    private static readonly AutoResetEvent reveil = new(false);
    private static volatile bool fin;
    private static int numero;

    // parent : le Compagnon qui nous a lancés ; s'il disparaît, on s'arrête en enregistrant les réglages.
    public static int Tourner(int parent, string? dossier = null)
    {
        string racine = dossier ?? Dossier;
        Environment.CurrentDirectory = racine;
        SetDllDirectoryW(racine);
        NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (nom, _, _) => nom == "lua51" ? NativeLibrary.Load(Path.Combine(racine, "lua51.dll")) : 0);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Noter("panne : " + e.ExceptionObject);
        using var ordre = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\CompagnonMoteurFin" + parent);
        ordre.Reset();
        connexion = new(false, EventResetMode.AutoReset, @"Local\CompagnonConnexion" + parent);
        int code = 0;
        // Les formules récursives demandent une grande pile.
        var fil = new Thread(() => code = Boucle(racine, parent, ordre), 256 * 1024 * 1024);
        fil.Start();
        fil.Join();
        return code;
    }

    private static int Boucle(string racine, int parent, EventWaitHandle ordre)
    {
        nint L = Nouvel(principal: true);
        if (!Executer(L, File.ReadAllBytes(Path.Combine(racine, "hote.lua")), "@hote.lua")) return 1;
        Noter($"moteur prêt en {horloge.ElapsedMilliseconds} ms");
        Process? pere = null;
        try { if (parent > 0) pere = Process.GetProcessById(parent); } catch (ArgumentException) { fin = true; }
        while (!fin && !ordre.WaitOne(0) && pere?.HasExited != true)
        {
            while (arrivees.TryDequeue(out var a))
                Appeler(L, a.Genre, a.Genre == "hote_appel" ? a.Valeurs : [(double)a.Tache, .. a.Valeurs]);
            Appeler(L, "hote_image"); // attend elle-même les demandes quand il n'y a rien à faire
        }
        Appeler(L, "hote_fin");
        lua_close(L);
        return 0;
    }

    private static nint Nouvel(bool principal)
    {
        nint L = luaL_newstate();
        luaL_openlibs(L);
        void F(string nom, delegate* unmanaged[Cdecl]<nint, int> f) { lua_pushcclosure(L, f, 0); lua_setfield(L, -10002, nom); }
        F("cs_time", &Temps); F("cs_log", &Log); F("cs_racine", &Racine); F("cs_mkdir", &Creer); F("cs_rmdir", &Retirer);
        F("cs_inflate", &Gonfler); F("cs_deflate", &Reduire); F("cs_fichiers", &Fichiers); F("cs_url", &Url); F("cs_fin", &Finir);
        F("cs_tache", &Tache); F("cs_abandon", &Abandon); F("cs_tourne", &Tourne); F("cs_renvoi", &Renvoi); F("cs_connexion", &Connexion);
        Executer(L, Encoding.UTF8.GetBytes("package.path = './?.lua;./lua/?.lua;./lua/?/init.lua'\npackage.cpath = './?.dll'"), "=chemins");
        return L;
    }

    private static bool Executer(nint L, byte[] code, string nom)
    {
        if (luaL_loadbuffer(L, code, code.Length, nom) == 0 && lua_pcall(L, 0, 0, 0) == 0) return true;
        Noter("erreur : " + Texte(L, -1));
        lua_settop(L, 0);
        return false;
    }

    private static void Appeler(nint L, string fonction, params object?[] valeurs)
    {
        lua_getfield(L, -10002, fonction);
        foreach (var v in valeurs) Pousser(L, v);
        if (lua_pcall(L, valeurs.Length, 0, 0) != 0) Noter($"{fonction} : {Texte(L, -1)}");
        lua_settop(L, 0);
    }

    // ---- Tâches : un script dans son propre état, sur son propre fil. ----

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Tache(nint L)
    {
        byte[] script = Octets(L, 1) ?? [];
        string offertes = Texte(L, 2), renvois = Texte(L, 3);
        int n = lua_gettop(L);
        var valeurs = new object?[Math.Max(0, n - 3)];
        for (int i = 0; i < valeurs.Length; i++) valeurs[i] = Valeur(L, i + 4);
        int id = Interlocked.Increment(ref numero);
        taches[id] = 0;
        new Thread(() =>
        {
            nint T = Nouvel(principal: false);
            var debut = new StringBuilder("GetScriptPath = cs_racine GetRuntimePath = cs_racine GetWorkDir = cs_racine MakeDir = cs_mkdir GetTime = cs_time\n");
            // Ces fonctions s'exécutent dans l'état principal, plus tard : rien n'est rendu.
            foreach (var r in renvois.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                debut.Append($"function {r}(...) cs_renvoi('{r}', ...) end\n");
            Executer(T, Encoding.UTF8.GetBytes(debut.ToString()), "=tache");
            if (luaL_loadbuffer(T, script, script.Length, "=tache") != 0) arrivees.Enqueue((id, "hote_tache_erreur", [Texte(T, -1)]));
            else
            {
                foreach (var v in valeurs) Pousser(T, v);
                if (lua_pcall(T, valeurs.Length, -1, 0) != 0) arrivees.Enqueue((id, "hote_tache_erreur", [Texte(T, -1)]));
                else if (taches.ContainsKey(id)) arrivees.Enqueue((id, "hote_tache_finie", [.. Enumerable.Range(1, lua_gettop(T)).Select(i => Valeur(T, i))]));
            }
            taches.TryRemove(id, out _);
            lua_close(T);
        }, 16 * 1024 * 1024) { IsBackground = true }.Start();
        lua_pushnumber(L, id);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Renvoi(nint L)
    {
        arrivees.Enqueue((0, "hote_appel", [.. Enumerable.Range(1, lua_gettop(L)).Select(i => Valeur(L, i))]));
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Abandon(nint L) { taches.TryRemove((int)lua_tonumber(L, 1), out _); return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Tourne(nint L) { lua_pushboolean(L, taches.ContainsKey((int)lua_tonumber(L, 1)) ? 1 : 0); return 1; }

    private static EventWaitHandle connexion = null!; // un signal par Compagnon : un essai ne touche pas celui du joueur
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Connexion(nint L) { lua_pushboolean(L, connexion.WaitOne(0) ? 1 : 0); return 1; }

    // ---- Fonctions offertes. Aucune ne laisse sortir une erreur .NET vers Lua. ----

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Temps(nint L) { lua_pushnumber(L, horloge.ElapsedMilliseconds); return 1; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Log(nint L) { Noter(Texte(L, 1)); return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Racine(nint L) { Pousser(L, Environment.CurrentDirectory.Replace('\\', '/')); return 1; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Finir(nint L) { fin = true; return 0; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Creer(nint L)
    {
        try { Directory.CreateDirectory(Texte(L, 1)); Pousser(L, true); return 1; }
        catch (Exception e) { Pousser(L, null); Pousser(L, e.Message); return 2; }
    }

    // Seulement un dossier vide, comme l'original.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Retirer(nint L)
    {
        try { Directory.Delete(Texte(L, 1), false); Pousser(L, true); return 1; }
        catch (Exception e) { Pousser(L, null); Pousser(L, e.Message); return 2; }
    }

    // Page de connexion au compte : seulement une adresse web.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Url(nint L)
    {
        try
        {
            if (Uri.TryCreate(Texte(L, 1), UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                using (Process.Start(new ProcessStartInfo(u!.AbsoluteUri) { UseShellExecute = true })) { }
        }
        catch (Exception e) { Noter("adresse : " + e.Message); }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Fichiers(nint L)
    {
        var t = new StringBuilder();
        try
        {
            string quoi = Texte(L, 1);
            bool dossiers = lua_toboolean(L, 2) != 0;
            string ou = Path.GetDirectoryName(quoi) is { Length: > 0 } d ? d : ".", motif = Path.GetFileName(quoi);
            if (motif == "") motif = "*";
            if (Directory.Exists(ou))
                foreach (var f in new DirectoryInfo(ou).EnumerateFileSystemInfos(motif))
                    if (f is DirectoryInfo == dossiers)
                        t.Append(f.Name).Append('\t').Append(f is FileInfo i ? i.Length : 0).Append('\t').Append(new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeSeconds()).Append('\n');
        }
        catch (Exception e) { Noter("recherche : " + e.Message); }
        Pousser(L, t.ToString());
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Gonfler(nint L)
    {
        try
        {
            using var z = new ZLibStream(new MemoryStream(Octets(L, 1) ?? []), CompressionMode.Decompress);
            using var m = new MemoryStream();
            z.CopyTo(m);
            Pousser(L, m.ToArray());
            return 1;
        }
        catch (Exception e) { Pousser(L, null); Pousser(L, e.Message); return 2; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Reduire(nint L)
    {
        try
        {
            using var m = new MemoryStream();
            using (var z = new ZLibStream(m, CompressionLevel.SmallestSize, true)) z.Write(Octets(L, 1) ?? []);
            Pousser(L, m.ToArray());
            return 1;
        }
        catch (Exception e) { Pousser(L, null); Pousser(L, e.Message); return 2; }
    }

    private static readonly Lock ecriture = new();
    private static void Noter(string t)
    {
        lock (ecriture)
            try
            {
                string f = Path.Combine(AppContext.BaseDirectory, "moteur.log");
                if (File.Exists(f) && new FileInfo(f).Length > 500_000) File.Delete(f);
                File.AppendAllText(f, $"{DateTime.Now:dd/MM HH:mm:ss}  {t}\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Échange de valeurs ----

    private static byte[]? Octets(nint L, int i)
    {
        nint p = lua_tolstring(L, i, out nint n);
        if (p == 0) return null;
        var o = new byte[n];
        Marshal.Copy(p, o, 0, (int)n);
        return o;
    }
    private static string Texte(nint L, int i) => Octets(L, i) is { } o ? Encoding.UTF8.GetString(o) : "";
    private static object? Valeur(nint L, int i) => lua_type(L, i) switch { 1 => lua_toboolean(L, i) != 0, 3 => lua_tonumber(L, i), 4 => Octets(L, i), _ => null };
    private static void Pousser(nint L, object? v)
    {
        switch (v)
        {
            case bool b: lua_pushboolean(L, b ? 1 : 0); break;
            case double d: lua_pushnumber(L, d); break;
            case string s: var u = Encoding.UTF8.GetBytes(s); lua_pushlstring(L, u, u.Length); break;
            case byte[] o: lua_pushlstring(L, o, o.Length); break;
            default: lua_pushnil(L); break;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool SetDllDirectoryW(string d);
    private const string Dll = "lua51";
    private const CallingConvention C = CallingConvention.Cdecl;
    [DllImport(Dll, CallingConvention = C)] private static extern nint luaL_newstate();
    [DllImport(Dll, CallingConvention = C)] private static extern void luaL_openlibs(nint L);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_close(nint L);
    [DllImport(Dll, CallingConvention = C)] private static extern int luaL_loadbuffer(nint L, byte[] b, nint n, [MarshalAs(UnmanagedType.LPStr)] string nom);
    [DllImport(Dll, CallingConvention = C)] private static extern int lua_pcall(nint L, int args, int res, int err);
    [DllImport(Dll, CallingConvention = C)] private static extern int lua_gettop(nint L);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_settop(nint L, int i);
    [DllImport(Dll, CallingConvention = C)] private static extern int lua_type(nint L, int i);
    [DllImport(Dll, CallingConvention = C)] private static extern nint lua_tolstring(nint L, int i, out nint n);
    [DllImport(Dll, CallingConvention = C)] private static extern double lua_tonumber(nint L, int i);
    [DllImport(Dll, CallingConvention = C)] private static extern int lua_toboolean(nint L, int i);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_pushnil(nint L);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_pushboolean(nint L, int b);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_pushnumber(nint L, double d);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_pushlstring(nint L, byte[] s, nint n);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_pushcclosure(nint L, delegate* unmanaged[Cdecl]<nint, int> f, int n);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_getfield(nint L, int i, [MarshalAs(UnmanagedType.LPStr)] string nom);
    [DllImport(Dll, CallingConvention = C)] private static extern void lua_setfield(nint L, int i, [MarshalAs(UnmanagedType.LPStr)] string nom);
}

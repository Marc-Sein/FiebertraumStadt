// FiebertraumStadt Builder
// Baut eine kleine Fiebertraum-Stadt aus den importierten Kenney-City-Kit-Assets.
// Aufruf: Unity -batchmode -executeMethod FebertraumBuilder.Build
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class FebertraumBuilder
{
    const string ProjectRoot = @"K:\ki\Projects\FiebertraumStadt";
    static string progressFile;
    static System.Random rnd = new System.Random(666);
    static float gridSpacing = 16f;
    static List<GameObject> placedBuildings = new List<GameObject>();
    // Phase 3: Zoning-Pools + Model-Cache
    static List<Model> modelsCache;
    static List<Model> poolComm = new List<Model>();
    static List<Model> poolInd = new List<Model>();
    static List<Model> poolLow = new List<Model>();
    static List<Model> poolSky = new List<Model>();
    static List<Model> poolAll = new List<Model>();
    static int carCount;

    static float TopY(GameObject go)
    {
        float top = go.transform.position.y;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            top = Mathf.Max(top, r.bounds.max.y);
        return top;
    }
    const int GridN = 10; // 10x10 Blaenze = GTA-Map-Groesse

    class Model
    {
        public string Path;
        public string Kit;
        public string Name;
        public GameObject Go;
        public Vector3 Size;
    }

    static void P(string m)
    {
        Debug.Log("[Febertraum] " + m);
        try { File.AppendAllText(progressFile, m + Environment.NewLine); } catch { }
    }

    [MenuItem("Fiebertraum/Stadt bauen")]
    public static void Build()
    {
        progressFile = Path.Combine(ProjectRoot, "build-progress.txt");
        File.WriteAllText(progressFile, "Start " + DateTime.Now + "\n");
        try
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            P("Neue Szene");
            AssetDatabase.Refresh();
            P("Assets importiert");

            SetupUrp();
            modelsCache = LoadModels();
            var models = modelsCache;
            SetupEnvironment();
            currentParent = new GameObject("Stadt").transform;
            BuildCity(models);
            BuildDreamOrbs();
            currentParent = new GameObject("Props").transform;
            BuildProps(models);
            BuildCars();
            DebugShaders();
            currentParent = new GameObject("Extras").transform;
            BuildExtras(models);
            currentParent = new GameObject("Atmosphaere").transform;
            BuildMoons();
            currentParent = null;
            SetupCamera();
            BuildPlayer();
            SetupPostFx();

            string dir = Path.Combine(ProjectRoot, "Assets", "Scenes");
            Directory.CreateDirectory(dir);
            EditorSceneManager.SaveScene(scene, Path.Combine(dir, "FebertraumStadt.unity"));
            P("Szene gespeichert");

            RenderScreenshot();
            RenderPlayerShot();
            RenderIntersectionShot();
            P("DONE");
        }
        catch (Exception e)
        {
            P("ERROR: " + e.Message + "\n" + e.StackTrace);
            throw;
        }
    }

    // ---------- URP ----------
    static void SetupUrp()
    {
        try
        {
            var urp = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            var rd = ScriptableObject.CreateInstance<UniversalRendererData>();
            var f = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null)
            {
                var existing = f.GetValue(urp) as Array;
                var items = new List<ScriptableRendererData>();
                if (existing != null)
                    foreach (var e in existing)
                        if (e != null) items.Add((ScriptableRendererData)e);
                items.Insert(0, rd); // unser Renderer auf Index 0
                var arr = new ScriptableRendererData[items.Count];
                items.CopyTo(arr, 0);
                f.SetValue(urp, arr);
                var di = typeof(UniversalRenderPipelineAsset).GetField("m_DefaultRendererIndex",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (di != null) di.SetValue(urp, 0);
            }
            AssetDatabase.CreateAsset(rd, "Assets/Settings/UniversalRenderer.asset");
            AssetDatabase.CreateAsset(urp, "Assets/Settings/UniversalRP.asset");
            GraphicsSettings.defaultRenderPipeline = urp;
            var qi = typeof(QualitySettings).GetProperty("renderPipeline");
            if (qi != null && qi.CanWrite) qi.SetValue(null, urp);
            P("URP-Asset eingerichtet: " + urp + " current=" +
              (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.GetType().Name : "null"));
        }
        catch (Exception e)
        {
            P("URP-Setup fehlgeschlagen (Built-in): " + e.Message);
        }
    }

    // ---------- Modelle laden ----------
    static List<Model> LoadModels()
    {
        var result = new List<Model>();
        string[] guids = AssetDatabase.FindAssets("", new[] { "Assets/StoreAssets" });
        foreach (var guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) continue;
            var rends = go.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) continue;
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            Vector3 size = b.size;
            if (size.x <= 0.001f || size.z <= 0.001f) continue;
            string kit = go.name; // Root-Name entspricht i.d.R. dem Modell; Kit aus Pfad
            string[] parts = path.Split('/');
            kit = parts.Length >= 2 ? parts[parts.Length - 2] : "unknown";
            result.Add(new Model
            {
                Path = path,
                Kit = kit,
                Name = Path.GetFileNameWithoutExtension(path),
                Go = go,
                Size = size
            });
        }
        P("Modelle geladen: " + result.Count);
        return result;
    }

    static Model Pick(List<Model> models, Func<Model, bool> pred, string fallbackName)
    {
        var m = models.FirstOrDefault(pred);
        if (m == null)
        {
            m = models.FirstOrDefault(x => x.Name == fallbackName);
        }
        return m;
    }

    static Transform currentParent;

    // ---------- Reale Masse (Charakter-Referenz 1.8m) ----------
    // Parametrisches Stadtsystem (nach ChatGPT-Tipp: Mesh API + Parameter)
    class RoadParams
    {
        public float roadW = 10f;    // Fahrbahnbreite in Metern
        public float sideW = 2f;     // Gehweg-Breite je Seite
        public float curbH = 0.15f;  // Buerrsteinhoehe
        public float setback = 1f;   // Mindestabstand Gebaeude-Front zu Gehweg
        public bool laneLines = true;
    }
    static RoadParams RP = new RoadParams();
    static Material concreteMat;
    static Material asphaltMat;
    static Material lineMat;

    static Material EnsureAsphalt()
    {
        if (asphaltMat == null)
        {
            asphaltMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            asphaltMat.SetColor("_BaseColor", new Color(0.04f, 0.04f, 0.06f));
            asphaltMat.SetColor("_Color", new Color(0.04f, 0.04f, 0.06f));
            asphaltMat.SetFloat("_Smoothness", 0.55f);
            asphaltMat.SetFloat("_Metallic", 0.3f);
            asphaltMat.SetFloat("_Glossiness", 0.55f);
        }
        return asphaltMat;
    }

    static Material EnsureLineMat()
    {
        if (lineMat == null)
        {
            lineMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            lineMat.SetColor("_BaseColor", new Color(0.75f, 0.72f, 0.6f));
            lineMat.SetColor("_Color", new Color(0.75f, 0.72f, 0.6f));
            lineMat.SetFloat("_Smoothness", 0.3f);
        }
        return lineMat;
    }

    // Ribbon-Mesh ueber eine Punktfolge — curve-faehig: pts duerfen jede Kurve sein
    static Mesh Ribbon(Vector3[] pts, float halfW, float y)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var tris = new List<int>();
        int n = pts.Length;
        for (int i = 0; i < n; i++)
        {
            Vector3 t = i == 0 ? (pts[1] - pts[0]).normalized
                    : i == n - 1 ? (pts[n - 1] - pts[n - 2]).normalized
                    : (pts[i + 1] - pts[i - 1]).normalized;
            t.y = 0f;
            if (t.sqrMagnitude < 1e-6f) t = Vector3.right;
            t.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, t);
            verts.Add(pts[i] + side * halfW + Vector3.up * y);
            verts.Add(pts[i] - side * halfW + Vector3.up * y);
            norms.Add(Vector3.up);
            norms.Add(Vector3.up);
        }
        for (int i = 0; i < n - 1; i++)
        {
            int a = i * 2, b = i * 2 + 1, c = (i + 1) * 2, d = (i + 1) * 2 + 1;
            tris.Add(a); tris.Add(b); tris.Add(c);
            tris.Add(b); tris.Add(d); tris.Add(c);
        }
        var me = new Mesh { name = "Ribbon" };
        me.SetVertices(verts);
        me.normals = norms.ToArray();
        me.SetTriangles(tris, 0);
        me.RecalculateBounds();
        return me;
    }

    static GameObject MeshGo(string name, Mesh me, Material mat)
    {
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = me;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        go.transform.parent = currentParent;
        return go;
    }

    // ---------- Phase 2: gemeinsames Knotensystem ----------
    // Knoten sind shared; Kanten referenzieren Knoten-Indizes.
    // Fahrbahnen/Gehwege werden an der Kreuzungsgrenze getrimmt:
    // keine ueberlappenden Gehwege, keine Luecken, kein Z-Fighting.
    // Eck-Pads verbinden die Gehwegnetze kreuzungsfrei.
    class CityNode
    {
        public Vector3 pos;
        public int i, j;
    }
    static List<CityNode> cityNodes = new List<CityNode>();

    static int NodeIndex(int i, int j) { return i * (GridN + 1) + j; }

    static void BuildNodeGraph()
    {
        cityNodes.Clear();
        for (int i = 0; i <= GridN; i++)
            for (int j = 0; j <= GridN; j++)
                cityNodes.Add(new CityNode { pos = new Vector3(i * gridSpacing, 0f, j * gridSpacing), i = i, j = j });
    }

    static void BuildRoadNetwork()
    {
        BuildNodeGraph();
        var am = EnsureAsphalt();
        var lm = EnsureLineMat();
        float hw = RP.roadW / 2f;
        float off = hw + RP.sideW / 2f + 0.05f; // kleiner Spalt: Gehweg ueberschneidet Fahrbahn nicht

        // Kreuzungs-Flaeche je Knoten (einmalig) + Eck-Gehweg-Pads
        foreach (var n in cityNodes)
        {
            // Plane-Primitive liegt flach (Quad steht senkrecht!) — Kreuzung als Asphalt-Flaeche
            var patch = GameObject.CreatePrimitive(PrimitiveType.Plane);
            UnityEngine.Object.DestroyImmediate(patch.GetComponent<Collider>());
            patch.name = "Kreuzung";
            patch.transform.localScale = new Vector3(RP.roadW / 10f, 1f, RP.roadW / 10f);
            patch.transform.position = n.pos + Vector3.up * 0.02f;
            patch.GetComponent<Renderer>().material = am;
            patch.transform.parent = currentParent;

            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    MakeSidewalk(n.pos + new Vector3(sx * off, 0f, sz * off), RP.sideW, false);

            // Zebrastreifen auf allen vier Zufahrten (Balken parallel zur Gehrichtung)
            Vector3[] appr = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            foreach (var d in appr)
            {
                Vector3 sd = Vector3.Cross(Vector3.up, d);
                Vector3 baseP = n.pos + d * (hw + 1.6f);
                bool dAlongX = (d == Vector3.right || d == Vector3.left);
                for (int s = -2; s <= 2; s++)
                {
                    var stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    UnityEngine.Object.DestroyImmediate(stripe.GetComponent<Collider>());
                    stripe.name = "Crosswalk";
                    stripe.transform.localScale = dAlongX
                        ? new Vector3(2.6f, 0.02f, 0.6f)
                        : new Vector3(0.6f, 0.02f, 2.6f);
                    stripe.transform.position = baseP + sd * (s * 1.7f) + Vector3.up * 0.035f;
                    stripe.GetComponent<Renderer>().material = lm;
                    stripe.transform.parent = currentParent;
                }
            }
        }

        // Kanten aus dem Graphen
        foreach (var a in cityNodes)
        {
            if (a.i < GridN) AddEdge(a, cityNodes[NodeIndex(a.i + 1, a.j)], true, am, lm, hw, off);
            if (a.j < GridN) AddEdge(a, cityNodes[NodeIndex(a.i, a.j + 1)], false, am, lm, hw, off);
        }
        P("Knoten: " + cityNodes.Count + " Kanten-Netz aktiv");
    }

    static void AddEdge(CityNode a, CityNode b, bool alongX, Material am, Material lm, float hw, float off)
    {
        Vector3 dir = (b.pos - a.pos).normalized;
        float fullLen = (b.pos - a.pos).magnitude;
        float trim = hw;              // Fahrbahn endet an der Kreuzungsgrenze
        float swTrim = hw + RP.sideW; // Gehweg endet vor der Kreuzungsecke

        // Fahrbahn-Ribbon getrimmt
        Vector3 pa = a.pos + dir * trim;
        Vector3 pb = b.pos - dir * trim;
        MeshGo("Strasse", Ribbon(new[] { pa, pb }, hw, 0.02f), am);

        // Markierungen: Randlinien + gestrichelte Mittellinie in einem Mesh
        if (RP.laneLines)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            Action<Vector3, Vector3, float> addQuad = (p, q, halfW) =>
            {
                Vector3 t = (q - p).normalized; t.y = 0f;
                Vector3 s = Vector3.Cross(Vector3.up, t);
                int o = verts.Count;
                verts.Add(p + s * halfW + Vector3.up * 0.035f);
                verts.Add(p - s * halfW + Vector3.up * 0.035f);
                verts.Add(q + s * halfW + Vector3.up * 0.035f);
                verts.Add(q - s * halfW + Vector3.up * 0.035f);
                norms.Add(Vector3.up); norms.Add(Vector3.up); norms.Add(Vector3.up); norms.Add(Vector3.up);
                tris.Add(o); tris.Add(o + 1); tris.Add(o + 2);
                tris.Add(o + 1); tris.Add(o + 3); tris.Add(o + 2);
            };
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            addQuad(pa + side * (hw - 0.35f), pb + side * (hw - 0.35f), 0.08f);
            addQuad(pa - side * (hw - 0.35f), pb - side * (hw - 0.35f), 0.08f);
            float len = (pb - pa).magnitude;
            for (float s = 3f; s + 2f < len - 3f; s += 5f)
                addQuad(pa + dir * s, pa + dir * (s + 2f), 0.08f);
            var me = new Mesh { name = "Markierungen" };
            me.SetVertices(verts);
            me.normals = norms.ToArray();
            me.SetTriangles(tris, 0);
            me.RecalculateBounds();
            MeshGo("Markierungen", me, lm);
        }

        // Gehwege getrimmt zwischen den Kreuzungsecken (Grundstuecksgrenze entlang der Kante)
        float sa = swTrim;
        float sb = fullLen - swTrim;
        float glen = sb - sa;
        if (glen > 0.5f)
        {
            Vector3 ga = a.pos + dir * sa;
            if (alongX)
            {
                MakeSidewalk(ga + Vector3.forward * off, glen, true);
                MakeSidewalk(ga - Vector3.forward * off, glen, true);
            }
            else
            {
                MakeSidewalk(ga + Vector3.right * off, glen, false);
                MakeSidewalk(ga - Vector3.right * off, glen, false);
            }
        }
    }

    static Material EnsureConcrete()
    {
        if (concreteMat == null)
        {
            concreteMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            concreteMat.SetColor("_BaseColor", new Color(0.50f, 0.50f, 0.52f));
            concreteMat.SetColor("_Color", new Color(0.50f, 0.50f, 0.52f));
            concreteMat.SetFloat("_Smoothness", 0.12f);
            concreteMat.SetFloat("_Metallic", 0f);
            concreteMat.SetFloat("_Glossiness", 0.12f);
        }
        return concreteMat;
    }

    // Prop an realer Hoehe platzieren (fremde Model-Groesse wird normiert)
    static GameObject PropAt(Model m, Vector3 pos, float targetH, float yaw, string name)
    {
        float s = targetH / Mathf.Max(m.Size.y, 0.01f);
        return Inst(m, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * s, name);
    }

    static void MakeSidewalk(Vector3 pos, float len, bool alongX)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.name = "Gehweg";
        go.transform.localScale = alongX ? new Vector3(len, RP.curbH, RP.sideW) : new Vector3(RP.sideW, RP.curbH, len);
        go.transform.position = pos + Vector3.up * (RP.curbH / 2f);
        go.GetComponent<Renderer>().material = EnsureConcrete();
        go.transform.parent = currentParent;
    }

    // Stromkasten aus Primitive (gibt es im Kit nicht) + gelegentlicher Neon-Streifen
    static void MakeStromKasten(Vector3 pos)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "Stromkasten";
        go.transform.localScale = new Vector3(1.2f, 1.6f, 0.8f);
        go.transform.position = pos + Vector3.up * 0.8f;
        var mat = new Material(EnsureConcrete());
        mat.SetColor("_BaseColor", new Color(0.30f, 0.32f, 0.30f));
        mat.SetColor("_Color", new Color(0.30f, 0.32f, 0.30f));
        go.GetComponent<Renderer>().material = mat;
        go.transform.parent = currentParent;
        if (rnd.Next(100) < 25)
        {
            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(strip.GetComponent<Collider>());
            strip.name = "NeonStreifen";
            strip.transform.parent = go.transform;
            strip.transform.localScale = new Vector3(0.9f, 0.12f, 0.05f);
            strip.transform.localPosition = new Vector3(0f, 0.3f, 0.42f);
            var sm = new Material(EnsureConcrete());
            sm.EnableKeyword("_EMISSION");
            Color[] neon = { new Color(1f, 0.15f, 0.65f), new Color(0.1f, 0.85f, 1f), new Color(1f, 0.5f, 0.05f) };
            sm.SetColor("_EmissionColor", neon[rnd.Next(neon.Length)]);
            strip.GetComponent<Renderer>().material = sm;
        }
    }

    // Apokalypse-Verkakung ohne Rescale (Yaw/Skalierung bleiben wie platziert)
    static void FeverTilt(GameObject go, bool heavy)
    {
        float roll = rnd.Next(100) < (heavy ? 55 : 30) ? (rnd.Next(2) - 0.5f) * (heavy ? 24f : 14f) : 0f;
        float pitch = rnd.Next(100) < (heavy ? 45 : 25) ? (rnd.Next(2) - 0.5f) * (heavy ? 20f : 12f) : 0f;
        float yawJit = rnd.Next(100) < 15 ? (rnd.Next(2) - 0.5f) * 30f : 0f;
        go.transform.Rotate(pitch, yawJit, roll, Space.World);
        if (rnd.Next(100) < (heavy ? 40 : 15))
            go.transform.position += Vector3.up * (2f + rnd.Next(6));
        if (rnd.Next(100) < 8) Neonize(go);
    }

    static void Neonize(GameObject go)
    {
        Color[] neon = { new Color(0.85f, 0.25f, 0.75f), new Color(0.15f, 0.75f, 0.9f),
                         new Color(0.9f, 0.5f, 0.1f), new Color(0.5f, 0.2f, 0.9f), new Color(0.25f, 0.9f, 0.5f) };
        Color c = neon[rnd.Next(neon.Length)];
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            try
            {
                // Kit-Shader nur uebernehmen wenn echtes URP-Lit; sonst frisches Lit-Asset
                // (fremde/defekte Shader rendern als Error-Magenta)
                Material src = r.sharedMaterial;
                Material mat;
                if (src != null && src.shader != null && src.shader.name == "Universal Render Pipeline/Lit")
                    mat = new Material(src);
                else
                    mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                if (mat.shader == null) continue;
                mat.SetColor("_BaseColor", c * 0.45f);
                mat.SetColor("_Color", c * 0.45f);
                r.material = mat;
            }
            catch { }
        }
    }

    static GameObject Inst(Model m, Vector3 pos, Quaternion rot, Vector3 scale, string name)
    {
        var go = (GameObject)UnityEngine.Object.Instantiate(m.Go, pos, rot);
        if (scale != Vector3.one) go.transform.localScale = scale;
        go.name = name + " (" + m.Name + ")";
        go.transform.parent = currentParent;
        return go;
    }

    // ---------- Umgebung ----------
    static void SetupEnvironment()
    {
        // Boden
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(80f, 1f, 80f);
        ground.transform.position = new Vector3(GridN * gridSpacing / 2f, -0.03f, GridN * gridSpacing / 2f);
        // Beton-Basis fuellt alle Luecken (Gehweg-Farbe); Strassen bleiben Asphalt-Models oben drauf
        ground.GetComponent<Renderer>().material = EnsureConcrete();

        // Nebel: dichter Fieber-Nebel
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = new Color(0.40f, 0.12f, 0.36f);
        RenderSettings.fogDensity = 0.006f; // Street-Mood; Aerail-Shots ueberschreiben tempor
        try
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            var skyProp = typeof(RenderSettings).GetProperty("ambientSky");
            if (skyProp != null) skyProp.SetValue(null, new Color(0.30f, 0.17f, 0.42f));
        }
        catch (Exception e) { P("Ambient: " + e.Message); }

        // Himmel
        try
        {
            var skyMat = new Material(Shader.Find("Custom/FeverDreamSky"));
            RenderSettings.skybox = skyMat;
            P("Himmel gesetzt");
        }
        catch (Exception e) { P("Himmel-Fehler: " + e.Message); }

        // Sonne: tief, krank-orange
        var sun = UnityEngine.Object.FindFirstObjectByType<Light>();
        if (sun == null)
        {
            var sg = new GameObject("Sun");
            sun = sg.AddComponent<Light>();
            sun.type = LightType.Directional;
        }
        sun.name = "Sun";
        sun.color = new Color(1.0f, 0.48f, 0.36f);
        sun.intensity = 0.95f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(63f, 141f, 0f);

        // Neon-Point-Lights
        Color[] neon = new[]
        {
            new Color(1.0f, 0.1f, 0.7f),   // Magenta
            new Color(0.1f, 0.9f, 1.0f),   // Cyan
            new Color(1.0f, 0.55f, 0.1f),  // Orange
            new Color(0.3f, 1.0f, 0.4f),   // Gruen
            new Color(0.6f, 0.2f, 1.0f),   // Violett
            new Color(1.0f, 0.1f, 0.7f),
            new Color(0.1f, 0.9f, 1.0f),
            new Color(1.0f, 0.55f, 0.1f),
            new Color(0.3f, 1.0f, 0.4f),
            new Color(0.6f, 0.2f, 1.0f)
        };
        float mid = GridN * gridSpacing / 2f;
        for (int i = 0; i < neon.Length; i++)
        {
            var lg = new GameObject("NeonLight" + i);
            var lp = lg.AddComponent<Light>();
            lp.type = LightType.Point;
            lp.color = neon[i];
            lp.range = 30f + rnd.Next(20);
            lp.intensity = 20f + rnd.Next(16);
            lg.transform.position = new Vector3(
                mid + (rnd.Next(2) - 0.5f) * GridN * gridSpacing * 0.8f,
                1.5f + rnd.Next(3),
                mid + (rnd.Next(2) - 0.5f) * GridN * gridSpacing * 0.8f);
        }
        P("Umgebung + Lichter");
    }

    // ---------- Stadt (Reale Masse: 1.8m Charakter, 10m Strasse, 2m Gehweg) ----------
    static void BuildCity(List<Model> models)
    {
        // Phase 3: typisierte Pools fuer Zoning
        poolComm = models.Where(m => m.Name.StartsWith("building-") && m.Kit.Contains("commercial")
            && !m.Name.Contains("low-detail") && !m.Name.Contains("skyscraper")).ToList();
        poolInd = models.Where(m => m.Name.StartsWith("building-") && m.Kit.Contains("industrial")
            && !m.Name.Contains("low-detail") && !m.Name.Contains("skyscraper")).ToList();
        poolLow = models.Where(m => m.Name.StartsWith("low-detail-building")).ToList();
        poolSky = models.Where(m => m.Name.Contains("skyscraper")).ToList();
        poolAll = poolComm.Concat(poolInd).Concat(poolLow).ToList();
        var allB = poolAll.Count > 0 ? poolAll : models.Where(m => m.Name.StartsWith("building-")).ToList();
        if (allB.Count == 0) { P("KEINE Gebaeude gefunden!"); return; }
        P("Zoning-Pools: comm=" + poolComm.Count + " ind=" + poolInd.Count + " low=" + poolLow.Count + " sky=" + poolSky.Count);

        gridSpacing = 70f; // 10m Strasse + 2x2m Gehweg + Baulinie + Blockinneres
        P("GridSpacing = " + gridSpacing);
        var g = GameObject.Find("Ground");
        if (g != null) g.transform.position = new Vector3(GridN * gridSpacing / 2f, -0.03f, GridN * gridSpacing / 2f);

        // Parametrischer Road-Generator (Mesh API): Fahrbahn + Markierungen + Gehwege + Auto-Kreuzungen
        BuildRoadNetwork();
        P("Strassennetz: Mesh-Generator " + RP.roadW + "m + Gehwege " + RP.sideW + "m");

        // Street-Wall: Gebaeude frontal an der Baulinie, Yaw gerastert, selektiver Z-Roll
        for (int i = 0; i < GridN; i++)
            for (int j = 0; j < GridN; j++)
                BuildBlockWalls(allB, i, j);

        // Wolkenkratzer: reale Hoehe 40-90m, heavy fever tilt
        if (poolSky.Count > 0)
        {
            for (int k = 0; k < 5; k++)
            {
                var m = poolSky[rnd.Next(poolSky.Count)];
                float w = 15f + rnd.Next(15), d = 15f + rnd.Next(15), h = 40f + rnd.Next(50);
                Vector3 pos = new Vector3(
                    (GridN / 2f + (rnd.Next(2) - 0.5f) * 1.2f) * gridSpacing,
                    0f,
                    (GridN / 2f + (rnd.Next(2) - 0.5f) * 1.2f) * gridSpacing);
                var go = Inst(m, pos, Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f),
                              new Vector3(w / m.Size.x, h / m.Size.y, d / m.Size.z), "Wolkenkratzer");
                FeverTilt(go, true);
                AddColliders(go);
                placedBuildings.Add(go);
            }
            P("Wolkenkratzer");
        }
        P("Gebaeude Pool: " + allB.Count);
    }

    // ---------- Phase 3: Zoning — Stadtstruktur statt Bloßem Gitter ----------
    enum Zone { Residential, Commercial, Industrial, Downtown }

    // Ring-basiert: Zentrum=Downtown, Mittelring=Commercial, Ecken=Industrial, Rest=Residential
    static Zone ZoneOf(int bi, int bj)
    {
        float mid = (GridN - 1) / 2f;
        float ring = Mathf.Max(Mathf.Abs(bi - mid), Mathf.Abs(bj - mid));
        if (ring <= 1.5f) return Zone.Downtown;
        if (ring <= 2.5f) return Zone.Commercial;
        if ((bi >= 7 && bj <= 2) || (bi <= 1 && bj >= 7)) return Zone.Industrial;
        return Zone.Residential;
    }

    // Ein Block: Zonentyp bestimmt Pool, Dichte, Hoehe und Zone-Props
    static void BuildBlockWalls(List<Model> allB, int bi, int bj)
    {
        Zone z = ZoneOf(bi, bj);
        var pool = z == Zone.Downtown && poolSky.Count > 0 ? poolSky
                 : z == Zone.Commercial && poolComm.Count > 0 ? poolComm
                 : z == Zone.Industrial && poolInd.Count > 0 ? poolInd
                 : allB;

        int cMin, cMax;
        float wMin, wMax, dMin, dMax, hMin, hMax, neonP, rollP;
        switch (z)
        {
            case Zone.Downtown:   cMin = 1; cMax = 2; wMin = 14f; wMax = 22f; dMin = 14f; dMax = 22f; hMin = 20f; hMax = 60f; neonP = 10; rollP = 12; break;
            case Zone.Commercial: cMin = 2; cMax = 3; wMin = 10f; wMax = 16f; dMin = 10f; dMax = 16f; hMin = 6f;  hMax = 18f; neonP = 14; rollP = 18; break;
            case Zone.Industrial: cMin = 1; cMax = 2; wMin = 14f; wMax = 24f; dMin = 12f; dMax = 20f; hMin = 5f;  hMax = 12f; neonP = 4;  rollP = 22; break;
            default:              cMin = 2; cMax = 4; wMin = 6f;  wMax = 12f; dMin = 8f;  dMax = 14f; hMin = 4f;  hMax = 12f; neonP = 4;  rollP = 15; break;
        }

        float inset = RP.roadW / 2f + RP.sideW + RP.setback; // Baulinie aus Knotensystem
        float margin = inset;
        float usable = gridSpacing - 2 * margin;
        for (int e = 0; e < 4; e++)
        {
            int count = cMin + rnd.Next(cMax - cMin + 1);
            for (int k = 0; k < count; k++)
            {
                var m = pool[rnd.Next(pool.Count)];
                float w = wMin + (float)rnd.Next(100) / 100f * (wMax - wMin);
                float d = dMin + (float)rnd.Next(100) / 100f * (dMax - dMin);
                float h = hMin + (float)rnd.Next(100) / 100f * (hMax - hMin);
                float along = margin + usable / count * (k + 0.5f) + (rnd.Next(2) - 0.5f) * 2f;
                Vector3 center; float yaw;
                if (e == 0) { center = new Vector3(bi * gridSpacing + along, 0f, bj * gridSpacing + inset + d / 2f); yaw = 180f; }
                else if (e == 1) { center = new Vector3(bi * gridSpacing + along, 0f, (bj + 1) * gridSpacing - inset - d / 2f); yaw = 0f; }
                else if (e == 2) { center = new Vector3(bi * gridSpacing + inset + d / 2f, 0f, bj * gridSpacing + along); yaw = 90f; }
                else { center = new Vector3((bi + 1) * gridSpacing - inset - d / 2f, 0f, bj * gridSpacing + along); yaw = 270f; }

                var go = Inst(m, center, Quaternion.Euler(0f, yaw, 0f),
                              new Vector3(w / m.Size.x, h / m.Size.y, d / m.Size.z), "Gebaeude");
                // Apokalypse je Zone dosiert
                if (rnd.Next(100) < rollP)
                {
                    go.transform.Rotate(0f, 0f, (rnd.Next(2) - 0.5f) * 20f, Space.World);
                    // Verkantet muss auf Kante/Kante-Ecke stehen: unten an Grundlinie setzen
                    float minY = float.MaxValue;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                        minY = Mathf.Min(minY, r.bounds.min.y);
                    if (minY < float.MaxValue) go.transform.position += Vector3.up * (-minY);
                }
                if (rnd.Next(100) < 8)
                    go.transform.position += Vector3.up * (1f + rnd.Next(3));
                if (rnd.Next(100) < neonP) Neonize(go);
                AddColliders(go);
                placedBuildings.Add(go);
            }
        }

        BuildZoneProps(z, bi, bj);

        // Wild-Fueller im Blockinneren (darf wilder sein)
        int wild = rnd.Next(3);
        for (int k = 0; k < wild; k++)
        {
            var m = allB[rnd.Next(allB.Count)];
            float w = 10f + rnd.Next(8), d = 10f + rnd.Next(8), h = 10f + rnd.Next(25);
            var go = Inst(m, new Vector3((bi + 0.5f) * gridSpacing + (rnd.Next(2) - 0.5f) * 20f, 0f,
                                         (bj + 0.5f) * gridSpacing + (rnd.Next(2) - 0.5f) * 20f),
                          Quaternion.identity, new Vector3(w / m.Size.x, h / m.Size.y, d / m.Size.z), "GebaeudeWild");
            FeverTilt(go, false);
            AddColliders(go);
            placedBuildings.Add(go);
        }
    }

    // Zone-typische Props pro Block (Geschaeft, Industrie, Wohnen, Downtown)
    static void BuildZoneProps(Zone z, int bi, int bj)
    {
        var models = modelsCache;
        if (models == null) return;
        Vector3 c = new Vector3((bi + 0.5f) * gridSpacing, 0f, (bj + 0.5f) * gridSpacing);
        var parasols = models.Where(m => m.Name.StartsWith("detail-parasol") || m.Name.StartsWith("detail-awning")).ToList();
        var signs = models.Where(m => m.Name.StartsWith("road-sign-")).ToList();
        var containers = models.Where(m => m.Name.StartsWith("shipping-container")).ToList();
        var dumpsters = models.Where(m => m.Name == "dumpster").ToList();
        var chimneys = models.Where(m => m.Name.StartsWith("chimney")).ToList();
        var benches = models.Where(m => m.Name.Contains("bench")).ToList();

        if (z == Zone.Commercial)
        {
            if (parasols.Count > 0 && rnd.Next(100) < 60)
                PropAt(parasols[rnd.Next(parasols.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 2.5f, rnd.Next(4) * 90f, "Shop");
            if (signs.Count > 0 && rnd.Next(100) < 50)
                PropAt(signs[rnd.Next(signs.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 2.5f, rnd.Next(4) * 90f, "Sign");
        }
        else if (z == Zone.Industrial)
        {
            for (int k = 0; k < 2 && containers.Count > 0; k++)
                PropAt(containers[rnd.Next(containers.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 2.6f, rnd.Next(4) * 90f, "Container");
            if (dumpsters.Count > 0 && rnd.Next(100) < 60)
                PropAt(dumpsters[rnd.Next(dumpsters.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 0.9f, rnd.Next(4) * 90f, "Muelleimer");
            if (chimneys.Count > 0 && rnd.Next(100) < 40)
            {
                var ch = PropAt(chimneys[rnd.Next(chimneys.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 30f, 0f, (rnd.Next(2) - 0.5f) * 30f), 8f + rnd.Next(4), rnd.Next(360), "Schornstein");
                ch.transform.Rotate((rnd.Next(2) - 0.5f) * 12f, 0f, (rnd.Next(2) - 0.5f) * 10f, Space.World);
            }
        }
        else if (z == Zone.Residential)
        {
            if (benches.Count > 0 && rnd.Next(100) < 40)
                PropAt(benches[rnd.Next(benches.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 0.9f, rnd.Next(4) * 90f, "Bank");
            if (dumpsters.Count > 0 && rnd.Next(100) < 30)
                PropAt(dumpsters[rnd.Next(dumpsters.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 40f, 0f, (rnd.Next(2) - 0.5f) * 40f), 0.9f, rnd.Next(4) * 90f, "Muelleimer");
        }
        else
        {
            if (signs.Count > 0 && rnd.Next(100) < 40)
                PropAt(signs[rnd.Next(signs.Count)], c + new Vector3((rnd.Next(2) - 0.5f) * 30f, 0f, (rnd.Next(2) - 0.5f) * 30f), 3f, rnd.Next(4) * 90f, "Sign");
        }
    }

    // Sammelbare Fiebertraum-Orb ueber der Stadt
    static void BuildDreamOrbs()
    {
        var orbMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        orbMat.SetColor("_BaseColor", new Color(0.9f, 0.5f, 1f));
        orbMat.EnableKeyword("_EMISSION");
        orbMat.SetColor("_EmissionColor", new Color(0.8f, 0.3f, 1f) * 2f);
        for (int i = 0; i < 25; i++)
        {
            var og = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            og.name = "Traumorph" + i;
            og.transform.localScale = Vector3.one * 0.5f;
            og.transform.position = new Vector3(
                rnd.Next(GridN) * gridSpacing + (float)rnd.Next(100) / 100f * gridSpacing,
                1.2f + (float)rnd.Next(200) / 100f * 2f,
                rnd.Next(GridN) * gridSpacing + (float)rnd.Next(100) / 100f * gridSpacing);
            og.GetComponent<Renderer>().material = orbMat;
            og.AddComponent<DreamOrb>();
            og.transform.parent = currentParent;
        }
        P("Traumorphs: 25");
    }

    static void PlaceStreet(Vector3 a, Vector3 b, Model straight, float fRoad, bool straightAlongX, float sLen, float cSize, bool horizontal)
    {
        float gap = gridSpacing - cSize;
        if (gap <= 0.5f) return;
        int n = Mathf.Max(1, Mathf.FloorToInt(gap / sLen));
        Vector3 dir = (b - a).normalized;
        float start = cSize * 0.5f + sLen * 0.5f;
        // Nur die Breiten-Achse auf 10m skalieren, Laenge bleibt Original
        Vector3 rs = straightAlongX ? new Vector3(1f, 1f, fRoad) : new Vector3(fRoad, 1f, 1f);
        for (int k = 0; k < n; k++)
        {
            Vector3 pos = a + dir * (start + k * sLen);
            float yaw = horizontal
                ? (straightAlongX ? 0f : 90f)
                : (straightAlongX ? 90f : 0f);
            // Fiebertraum: gelegentlich schraeg/verkantet
            float extra = rnd.Next(10) == 0 ? (rnd.Next(2) - 0.5f) * 12f : 0f;
            Inst(straight, pos, Quaternion.Euler(0f, yaw + extra, 0f), rs, "Strasse");

            // Beton-Gehweg links und rechts der Fahrbahn (parametrisch)
            float off = RP.roadW / 2f + RP.sideW / 2f;
            if (horizontal)
            {
                MakeSidewalk(pos + Vector3.forward * off, sLen, true);
                MakeSidewalk(pos - Vector3.forward * off, sLen, true);
            }
            else
            {
                MakeSidewalk(pos + Vector3.right * off, sLen, false);
                MakeSidewalk(pos - Vector3.right * off, sLen, false);
            }
        }
    }

    static void Feverify(GameObject go, bool heavy = false, float bs = 1f)
    {
        float roll = rnd.Next(100) < (heavy ? 55 : 30) ? (rnd.Next(2) - 0.5f) * (heavy ? 24f : 14f) : 0f;
        float pitch = rnd.Next(100) < (heavy ? 45 : 25) ? (rnd.Next(2) - 0.5f) * (heavy ? 20f : 12f) : 0f;
        float yaw = rnd.Next(100) < 20 ? rnd.Next(360) : rnd.Next(4) * 90f;
        go.transform.rotation = Quaternion.Euler(pitch, yaw, roll);

        // Stauchung/Dehnung
        float sx = (0.7f + (float)rnd.Next(60) / 100f * 0.8f) * bs;
        float sy = (heavy ? 1.6f + (float)rnd.Next(120) / 100f : (rnd.Next(100) < 25 ? 1.5f + (float)rnd.Next(130) / 100f : 0.85f + (float)rnd.Next(50) / 100f * 0.5f)) * bs;
        float sz = (0.7f + (float)rnd.Next(60) / 100f * 0.8f) * bs;
        go.transform.localScale = new Vector3(sx, sy, sz);

        // Schweben
        if (rnd.Next(100) < (heavy ? 40 : 18))
            go.transform.position += Vector3.up * (3f + rnd.Next(8));

        // Neon-Emission manchmal
        if (rnd.Next(100) < 12)
        {
            Color[] neon = new[]
            {
                new Color(1f, 0.15f, 0.65f), new Color(0.1f, 0.85f, 1f),
                new Color(1f, 0.5f, 0.05f), new Color(0.55f, 0.15f, 1f), new Color(0.2f, 1f, 0.45f)
            };
            Color c = neon[rnd.Next(neon.Length)];
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                try
                {
                    var mat = new Material(r.sharedMaterial);
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", c * 0.35f);
                    mat.SetColor("_BaseColor", c * 0.22f); // Gebaeude koennen nur noch neon-getoent, nicht plain weiss
                    mat.SetColor("_Color", c * 0.22f);
                    r.material = mat;
                }
                catch { }
            }
        }
    }

    // ---------- Props entlang der Gehwege (Reale Masse, normalisierte Hoehe) ----------
    static void BuildProps(List<Model> models)
    {
        var lamps = models.Where(m => m.Name.StartsWith("light-")).ToList();
        var tl = models.Where(m => m.Name.StartsWith("traffic-light") && !m.Name.Contains("object")).ToList();
        var dumpsters = models.Where(m => m.Name == "dumpster").ToList();
        var signs = models.Where(m => m.Name.StartsWith("road-sign-")).ToList();
        var cones = models.Where(m => m.Name == "construction-cone").ToList();
        var barriers = models.Where(m => m.Name.StartsWith("construction-barrier") || m.Name.StartsWith("construction-fence")).ToList();
        var bridges = models.Where(m => m.Name == "road-bridge").ToList();
        var pillars = models.Where(m => m.Name.StartsWith("bridge-pillar")).ToList();
        var chimneys = models.Where(m => m.Name.StartsWith("chimney")).ToList();

        // Street Furniture an Knoten auf der Gehweg-Linie (6-7m von Strassenmitte)
        for (int i = 0; i <= GridN; i++)
            for (int j = 0; j <= GridN; j++)
            {
                Vector3 p = new Vector3(i * gridSpacing, 0f, j * gridSpacing);
                if (lamps.Count > 0 && (i + j) % 2 == 0)
                    PropAt(lamps[rnd.Next(lamps.Count)], p + new Vector3(6f, 0f, 6f), 4f, rnd.Next(4) * 90f, "Laterne");
                if (tl.Count > 0 && rnd.Next(100) < 40)
                    PropAt(tl[rnd.Next(tl.Count)], p + new Vector3(5.5f, 0f, 5.5f), 3.5f, rnd.Next(4) * 90f, "Ampel");
                if (dumpsters.Count > 0 && rnd.Next(100) < 35)
                    PropAt(dumpsters[rnd.Next(dumpsters.Count)], p + new Vector3(6.5f, 0f, -6.5f), 0.9f, rnd.Next(4) * 90f, "Muelleimer");
                if (signs.Count > 0 && rnd.Next(100) < 30)
                    PropAt(signs[rnd.Next(signs.Count)], p + new Vector3(-6f, 0f, 6f), 3f, rnd.Next(4) * 90f, "Sign");
                if (rnd.Next(100) < 50) MakeStromKasten(p + new Vector3(-6.5f, 0f, -6.5f));
            }

        // Muell-Halden: geknicktes Papier + Tuetensplitter entlang der Gehwege
        var litterMat = new Material(EnsureConcrete());
        litterMat.SetColor("_BaseColor", new Color(0.15f, 0.14f, 0.16f));
        litterMat.SetColor("_Color", new Color(0.15f, 0.14f, 0.16f));
        for (int c = 0; c < 40; c++)
        {
            Vector3 bp = new Vector3(rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 66f, 0f,
                                     rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 66f);
            int n = 3 + rnd.Next(6);
            for (int k = 0; k < n; k++)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());
                float s = 0.08f + (float)rnd.Next(30) / 100f;
                cube.transform.localScale = new Vector3(s, s * 0.5f, s);
                cube.transform.position = bp + new Vector3((rnd.Next(2) - 0.5f) * 3f, s * 0.25f, (rnd.Next(2) - 0.5f) * 3f);
                cube.transform.rotation = Quaternion.Euler(0f, rnd.Next(360), 0f);
                cube.GetComponent<Renderer>().material = litterMat;
                cube.transform.parent = currentParent;
            }
        }

        // Baustelle
        for (int k = 0; k < 12 && cones.Count > 0; k++)
            PropAt(cones[0], new Vector3(rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 60f, 0f,
                                         rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 60f),
                   0.7f, rnd.Next(360), "Koegel");
        for (int k = 0; k < 8 && barriers.Count > 0; k++)
            PropAt(barriers[rnd.Next(barriers.Count)], new Vector3(rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 60f, 0f,
                                         rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 60f),
                   1.2f, rnd.Next(360), "Barriere");

        // Schwebende Brueckenstuecke: Spanne 20m, Pfeiler bis Boden
        for (int k = 0; k < 4 && bridges.Count > 0; k++)
        {
            float span = Math.Max(bridges[0].Size.x, bridges[0].Size.z);
            float s = 20f / Math.Max(span, 0.01f);
            var bg = Inst(bridges[0],
                new Vector3(GridN * gridSpacing / 2f + (rnd.Next(2) - 0.5f) * 60f, 14f + rnd.Next(12), GridN * gridSpacing / 2f + (rnd.Next(2) - 0.5f) * 60f),
                Quaternion.Euler((rnd.Next(2) - 0.5f) * 8f, rnd.Next(360), (rnd.Next(2) - 0.5f) * 6f),
                Vector3.one * s, "SchwebendeBruecke");
            if (pillars.Count > 0)
            {
                float ph = bg.transform.position.y;
                Inst(pillars[rnd.Next(pillars.Count)],
                    bg.transform.position + new Vector3((rnd.Next(2) - 0.5f) * 10f, -ph / 2f, (rnd.Next(2) - 0.5f) * 10f),
                    Quaternion.identity, new Vector3(s, ph / Math.Max(pillars[0].Size.y, 0.01f), s), "Pfeiler");
            }
        }

        // Verkantete Schornsteine: 6-10m, stehen am Boden
        for (int k = 0; k < 3 && chimneys.Count > 0; k++)
        {
            var ch = PropAt(chimneys[rnd.Next(chimneys.Count)],
                new Vector3(rnd.Next(GridN + 1) * gridSpacing, 0f, rnd.Next(GridN + 1) * gridSpacing),
                6f + rnd.Next(4), rnd.Next(360), "Schornstein");
            ch.transform.Rotate((rnd.Next(2) - 0.5f) * 20f, 0f, (rnd.Next(2) - 0.5f) * 15f, Space.World);
        }

        P("Props platziert");
    }

    // ---------- Extras: 10 Feature-Sets aus den Store-Assets ----------
    static void BuildExtras(List<Model> models)
    {
        var rooftops = models.Where(m => m.Name == "water-tower" || m.Name == "windmill" || m.Name == "windmill-low"
            || m.Name.StartsWith("solar-panel") || m.Name.StartsWith("detail-tank")).ToList();
        var billboards = models.Where(m => m.Name.StartsWith("sign-highway-detailed") || m.Name == "sign-highway-wide").ToList();
        var signs = models.Where(m => m.Name.StartsWith("road-sign-")).ToList();
        var tls = models.Where(m => m.Name.StartsWith("traffic-light") && !m.Name.Contains("object")).ToList();
        var parasols = models.Where(m => m.Name.StartsWith("detail-parasol") || m.Name.StartsWith("detail-awning")).ToList();
        var containers = models.Where(m => m.Name.StartsWith("shipping-container")).ToList();
        var dumpsters = models.Where(m => m.Name == "dumpster").ToList();
        var fences = models.Where(m => m.Name.StartsWith("construction-fence")).ToList();
        var cones = models.Where(m => m.Name == "construction-cone").ToList();
        var clights = models.Where(m => m.Name == "construction-light").ToList();
        var poles = models.Where(m => m.Name.StartsWith("electricity-pole")).ToList();
        var wires = models.Where(m => m.Name.StartsWith("electricity-wires")).ToList();

        // 1+2: Rooftop-Props (Wassertuerm/Windmuehl/Solar/Tanks) + Billboards auf Gebaeuden
        foreach (var go in placedBuildings)
        {
            if (go == null) continue;
            float top = TopY(go);
            Vector3 bp = go.transform.position;
            if (rooftops.Count > 0 && rnd.Next(100) < 40)
            {
                var r = rooftops[rnd.Next(rooftops.Count)];
                var prop = Inst(r, new Vector3(bp.x, top, bp.z),
                    Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * (2f + rnd.Next(40) / 10f), "Rooftop");
                prop.transform.SetParent(go.transform, true);
            }
            if (billboards.Count > 0 && rnd.Next(100) < 20)
            {
                var bb = Inst(billboards[rnd.Next(billboards.Count)], new Vector3(bp.x, top + 1f, bp.z),
                    Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * (2f + rnd.Next(15) / 10f), "Billboard");
                bb.transform.SetParent(go.transform, true);
            }
        }

        // 3: Strommasten + Leitungen entlang horizontaler Linien
        for (int j = 0; j <= GridN; j++)
            for (int i = 0; i < GridN; i++)
            {
                if (poles.Count == 0 || rnd.Next(100) >= 18) continue;
                Vector3 a = new Vector3(i * gridSpacing, 0f, j * gridSpacing);
                Inst(poles[rnd.Next(poles.Count)], a + Vector3.right * (rnd.Next(2) - 0.5f) * 4f,
                     Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * 2f, "Mast");
                if (wires.Count > 0 && rnd.Next(100) < 60)
                {
                    var w = wires[rnd.Next(wires.Count)];
                    float sc = Mathf.Clamp(gridSpacing / Mathf.Max(w.Size.x, 0.1f), 1f, 40f);
                    Inst(w, a + Vector3.right * gridSpacing * 0.5f + Vector3.up * (5f + rnd.Next(30) / 10f),
                         Quaternion.identity, new Vector3(sc, 1f, 1f), "Leitung");
                }
            }

        // 4+5: Ampeln (60%) + Strassenschilder (30%) an Kreuzungen
        for (int i = 0; i <= GridN; i++)
            for (int j = 0; j <= GridN; j++)
            {
                Vector3 p = new Vector3(i * gridSpacing, 0f, j * gridSpacing);
                if (tls.Count > 0 && rnd.Next(100) < 60)
                    Inst(tls[rnd.Next(tls.Count)], p + new Vector3(2f, 0f, 2f),
                         Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * 2f, "Ampel");
                if (signs.Count > 0 && rnd.Next(100) < 30)
                    Inst(signs[rnd.Next(signs.Count)], p + new Vector3(-2.5f, 0f, 2f),
                         Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * 2f, "Sign");
            }

        // 6: Baustellen-Cluster (Zaunring + Kegel + Baustellenlicht)
        for (int c = 0; c < 3; c++)
        {
            Vector3 center = new Vector3((rnd.Next(GridN) + 0.5f) * gridSpacing, 0f, (rnd.Next(GridN) + 0.5f) * gridSpacing);
            for (int k = 0; k < 8 && fences.Count > 0; k++)
            {
                float ang = k / 8f * Mathf.PI * 2f;
                Vector3 off = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * gridSpacing * 0.35f;
                Inst(fences[rnd.Next(fences.Count)], center + off,
                     Quaternion.Euler(0f, ang * 57.2958f, 0f), Vector3.one * 2f, "Fence");
            }
            for (int k = 0; k < 6 && cones.Count > 0; k++)
                Inst(cones[0], center + new Vector3((rnd.Next(2) - 0.5f) * gridSpacing * 0.4f, 0f, (rnd.Next(2) - 0.5f) * gridSpacing * 0.4f),
                     Quaternion.Euler(0f, rnd.Next(360), 0f), Vector3.one * 2f, "Koegel");
            if (clights.Count > 0 && rnd.Next(100) < 70)
                Inst(clights[0], center, Quaternion.identity, Vector3.one * 2f, "Baustellenlicht");
        }

        // 7: Junk-Halden: Container gestapelt + Dumpsters
        for (int c = 0; c < 4; c++)
        {
            Vector3 center = new Vector3((rnd.Next(GridN) + 0.5f) * gridSpacing, 0f, (rnd.Next(GridN) + 0.5f) * gridSpacing);
            int stack = 3 + rnd.Next(4);
            for (int k = 0; k < stack && containers.Count > 0; k++)
                Inst(containers[rnd.Next(containers.Count)],
                     center + new Vector3((rnd.Next(2) - 0.5f) * 6f, k * 2.6f, (rnd.Next(2) - 0.5f) * 6f),
                     Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * 2f, "Container");
            for (int k = 0; k < 2 && dumpsters.Count > 0; k++)
                Inst(dumpsters[rnd.Next(dumpsters.Count)],
                     center + new Vector3((rnd.Next(2) - 0.5f) * 8f, 0f, (rnd.Next(2) - 0.5f) * 8f),
                     Quaternion.Euler(0f, rnd.Next(4) * 90f, 0f), Vector3.one * 2f, "Dumpster");
        }

        // 8: Strassen-Cafes: Parasols + Awings an Gehsteigen
        for (int k = 0; k < 10 && parasols.Count > 0; k++)
        {
            Vector3 p = new Vector3(rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 4f, 0f,
                                    rnd.Next(GridN + 1) * gridSpacing + (rnd.Next(2) - 0.5f) * 4f);
            Inst(parasols[rnd.Next(parasols.Count)], p, Quaternion.Euler(0f, rnd.Next(360), 0f), Vector3.one * 2f, "Cafe");
            if (rnd.Next(100) < 50)
                Inst(parasols[rnd.Next(parasols.Count)], p + new Vector3(1.5f, 0f, 1.5f),
                     Quaternion.Euler(0f, rnd.Next(360), 0f), Vector3.one * 2f, "Awning");
        }

        // 9: Bruecken-Netz: mehr schwebende Bruecken mit Pfeilern
        var bridges = models.Where(m => m.Name == "road-bridge").ToList();
        var pillars = models.Where(m => m.Name.StartsWith("bridge-pillar")).ToList();
        for (int k = 0; k < 6 && bridges.Count > 0; k++)
        {
            var bg = Inst(bridges[0],
                new Vector3(rnd.Next(GridN + 1) * gridSpacing, 20f + rnd.Next(30), rnd.Next(GridN + 1) * gridSpacing),
                Quaternion.Euler((rnd.Next(2) - 0.5f) * 8f, rnd.Next(2) * 90f, (rnd.Next(2) - 0.5f) * 6f),
                Vector3.one * 3f, "SchwebendeBruecke");
            if (pillars.Count > 0)
                Inst(pillars[rnd.Next(pillars.Count)], bg.transform.position + Vector3.down * 8f,
                     Quaternion.identity, Vector3.one * 3f, "Pfeiler");
        }

        // 10: Schlotterfeld: verkantete Schornsteine als Skyline-Detail
        var chimneys = models.Where(m => m.Name.StartsWith("chimney")).ToList();
        for (int k = 0; k < 10 && chimneys.Count > 0; k++)
            Inst(chimneys[rnd.Next(chimneys.Count)],
                 new Vector3(rnd.Next(GridN + 1) * gridSpacing, 8f + rnd.Next(20), rnd.Next(GridN + 1) * gridSpacing),
                 Quaternion.Euler((rnd.Next(2) - 0.5f) * 50f, rnd.Next(360), (rnd.Next(2) - 0.5f) * 40f),
                 Vector3.one * 3f, "Schlotterfeld");

        P("Extras platziert (10 Features)");
    }

    // ---------- Monde ----------
    static void BuildMoons()
    {
        MakeMoon(new Vector3(240f, 70f, 420f), 60f, new Color(0.95f, 0.55f, 0.8f));
        MakeMoon(new Vector3(-300f, 90f, 470f), 26f, new Color(0.4f, 0.9f, 1f));
        P("Monde");
    }

    static void MakeMoon(Vector3 pos, float size, Color col)
    {
        var moon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        moon.name = "Moon";
        moon.transform.parent = currentParent;
        moon.transform.localScale = Vector3.one * size;
        moon.transform.position = pos;
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        mat.SetColor("_BaseColor", col);
        mat.SetColor("_Color", col);
        mat.EnableKeyword("_EMISSION");
        mat.SetColor("_EmissionColor", col * 1.6f);
        moon.GetComponent<Renderer>().material = mat;
    }

    // ---------- Kamera ----------
    static void SetupCamera()
    {
        var cam = Camera.main;
        if (cam == null)
        {
            var cg = new GameObject("Camera");
            cam = cg.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
        }
        float mid = GridN * gridSpacing / 2f;
        Vector3 center = new Vector3(mid, 3f, mid);
        // Aerial-Ueberblick: über den Dächern, damit Zoning und Straßennetz lesbar sind
        cam.transform.position = center + new Vector3(-gridSpacing * 7f, gridSpacing * 5.4f, -gridSpacing * 7f);
        cam.transform.LookAt(center + Vector3.up * 15f);
        cam.transform.Rotate(0f, 0f, 5f, Space.Self); // Dutch Angle
        cam.fieldOfView = 55f;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 3000f;
        cam.allowHDR = true;
        cam.aspect = 16f / 9f;
        P("Kamera: " + cam.transform.position);
    }

    // ---------- Post-FX ----------
    static void SetupPostFx()
    {
        try
        {
            var go = new GameObject("PostFX");
            var vol = go.AddComponent<Volume>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            vol.profile = profile;

            var asm = typeof(UniversalRenderPipelineAsset).Assembly;
            var compTypes = asm.GetTypes()
                .Where(t => typeof(VolumeComponent).IsAssignableFrom(t) && !t.IsAbstract)
                .ToArray();

            string[] wanted = { "Bloom", "ChromaticAberration", "Vignette", "FilmGrain",
                                "ColorAdjustments", "ColorGrading", "DepthOfField", "MotionBlur" };

            var addByType = typeof(VolumeProfile).GetMethod("Add", new[] { typeof(Type), typeof(bool) })
                         ?? typeof(VolumeProfile).GetMethod("Add", new[] { typeof(Type) });

            int applied = 0;
            foreach (var t in compTypes)
            {
                if (!wanted.Any(w => t.Name.Contains(w))) continue;
                try
                {
                    VolumeComponent comp = null;
                    if (addByType != null)
                    {
                        try { comp = (VolumeComponent)addByType.Invoke(profile, new object[] { t, false }); }
                        catch { comp = (VolumeComponent)addByType.Invoke(profile, new object[] { t }); }
                    }
                    if (comp == null) { P("PostFX: Add fehlgeschlagen fuer " + t.Name); continue; }
                    comp.active = true;

                    // Parameter aufjagen
                    SetFloat(comp, "ntensity", 1.2f);      // Bloom-Intensitaet etc. (geduempft)
                    SetFloat(comp, "hreshold", 0.9f);      // Bloom nur fuer helle Emissionen
                    SetFloat(comp, "aturat", 1.15f);       // Saeettigung zurueckgenommen
                    SetFloat(comp, "ontrast", 1.25f);
                    SetFloat(comp, "ostExposure", 0.25f);
                    SetFloat(comp, "ntersity", 0.85f);     // ChromaticAberration
                    P("PostFX: " + t.Name);
                    applied++;
                }
                catch (Exception e) { P("PostFX skip " + t.Name + ": " + e.Message); }
            }
            P("PostFX komponponenten: " + applied);
        }
        catch (Exception e) { P("PostFX-Fehler: " + e.Message); }
    }

    static void SetFloat(object comp, string contains, float value)
    {
        try
        {
            var fields = comp.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            foreach (var f in fields)
            {
                if (f.FieldType != typeof(float)) continue;
                if (!f.Name.ToLower().Contains(contains.ToLower())) continue;
                f.SetValue(comp, value);
                return;
            }
        }
        catch { }
    }

    // Kollider aus Renderer-Bounds, damit man nicht durch Gebaeude laeuft
    static void AddColliders(GameObject go)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponent<Collider>() != null) continue;
            var bc = r.gameObject.AddComponent<BoxCollider>();
            bc.center = r.localBounds.center;
            bc.size = r.localBounds.size;
        }
    }

    // ---------- Player ----------
    static GameObject Part(GameObject parent, string name, PrimitiveType pt, Vector3 scale, Vector3 pos, Material mat)
    {
        var p = GameObject.CreatePrimitive(pt);
        UnityEngine.Object.DestroyImmediate(p.GetComponent<Collider>());
        p.name = name;
        p.transform.parent = parent.transform;
        p.transform.localScale = scale;
        p.transform.localPosition = pos;
        p.GetComponent<Renderer>().material = mat;
        return p;
    }

    static void BuildPlayer()
    {
        var pg = new GameObject("Player");
        float mid = GridN * gridSpacing / 2f;
        pg.transform.position = new Vector3(mid, 0.2f, mid); // zentrale Kreuzung, mitten im Stadtnetz

        var cc = pg.AddComponent<CharacterController>();
        cc.height = 1.8f;
        cc.radius = 0.35f;
        cc.center = new Vector3(0f, 0.9f, 0f);
        cc.stepOffset = 0.3f;

        pg.AddComponent<PlayerController>();

        var bodyMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        bodyMat.SetColor("_BaseColor", new Color(0.48f, 0.44f, 0.50f)); // hell genug gegen den Himmel zu lesen
        bodyMat.SetColor("_Color", new Color(0.48f, 0.44f, 0.50f));
        bodyMat.SetFloat("_Glossiness", 0.4f);

        var glowMat = new Material(bodyMat);
        glowMat.EnableKeyword("_EMISSION");
        glowMat.SetColor("_EmissionColor", new Color(0.1f, 0.9f, 1f) * 1.5f);

        Part(pg, "Torso", PrimitiveType.Capsule, new Vector3(0.42f, 0.38f, 0.42f), new Vector3(0f, 1.0f, 0f), bodyMat);
        Part(pg, "Head", PrimitiveType.Sphere, new Vector3(0.45f, 0.45f, 0.45f), new Vector3(0f, 1.58f, 0f), bodyMat);
        Part(pg, "ArmL", PrimitiveType.Capsule, new Vector3(0.14f, 0.25f, 0.14f), new Vector3(-0.28f, 1.05f, 0f), bodyMat);
        Part(pg, "ArmR", PrimitiveType.Capsule, new Vector3(0.14f, 0.25f, 0.14f), new Vector3(0.28f, 1.05f, 0f), bodyMat);
        Part(pg, "LegL", PrimitiveType.Capsule, new Vector3(0.16f, 0.30f, 0.16f), new Vector3(-0.12f, 0.35f, 0f), bodyMat);
        Part(pg, "LegR", PrimitiveType.Capsule, new Vector3(0.16f, 0.30f, 0.16f), new Vector3(0.12f, 0.35f, 0f), bodyMat);
        Part(pg, "EyeL", PrimitiveType.Sphere, new Vector3(0.08f, 0.08f, 0.08f), new Vector3(-0.09f, 1.60f, 0.20f), glowMat);
        Part(pg, "EyeR", PrimitiveType.Sphere, new Vector3(0.08f, 0.08f, 0.08f), new Vector3(0.09f, 1.60f, 0.20f), glowMat);

        var cg = new GameObject("PlayerCam");
        cg.transform.parent = pg.transform;
        var cam = cg.AddComponent<Camera>();
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 600f;
        cam.fieldOfView = 60f;
        cam.transform.localPosition = new Vector3(0f, 1.6f, -4.5f);

        P("Player erstellt: " + pg.transform.position);
    }

    // ---------- Verlassene Autos (GTA-Vibe, Primitives) ----------
    static void BuildCars()
    {
        carCount = 0;
        Color[] paint =
        {
            new Color(0.35f, 0.08f, 0.10f), new Color(0.10f, 0.14f, 0.30f),
            new Color(0.30f, 0.30f, 0.32f), new Color(0.22f, 0.26f, 0.14f),
            new Color(0.40f, 0.20f, 0.10f)
        };
        var glassMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        glassMat.SetColor("_BaseColor", new Color(0.05f, 0.05f, 0.08f));
        glassMat.SetFloat("_Smoothness", 0.8f);

        for (int i = 0; i <= GridN; i++)
            for (int j = 0; j <= GridN; j++)
            {
                Vector3 p = new Vector3(i * gridSpacing, 0f, j * gridSpacing);
                for (int dir = 0; dir < 2; dir++)
                {
                    if (dir == 0 && i == GridN) continue;
                    if (dir == 1 && j == GridN) continue;
                    if (rnd.Next(100) >= 30) continue;
                    bool alongX = dir == 0;
                    Vector3 d = alongX ? Vector3.right : Vector3.forward;
                    Vector3 sd = Vector3.Cross(Vector3.up, d);
                    float t = 12f + (float)rnd.Next(40) / 100f * (gridSpacing - 24f);
                    float sideOff = (rnd.Next(2) - 0.5f) * 2f * (RP.roadW / 2f - 1.5f);
                    Vector3 pos = p + d * t + sd * sideOff;
                    float yaw = alongX ? 0f : 90f;
                    if (rnd.Next(100) < 40) yaw += (rnd.Next(2) - 0.5f) * 50f; // falsch geparkt
                    MakeCar(pos, yaw, alongX, paint[rnd.Next(paint.Length)], glassMat);
                }
            }
        P("Cars: " + carCount);
    }

    static void MakeCar(Vector3 pos, float yaw, bool alongX, Color paint, Material glass)
    {
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Car";
        float len = 4.2f, wid = 1.9f, hei = 0.9f;
        body.transform.localScale = alongX ? new Vector3(len, hei, wid) : new Vector3(wid, hei, len);
        body.transform.position = pos + Vector3.up * 0.45f;
        body.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        var bm = new Material(EnsureConcrete());
        bm.SetColor("_BaseColor", paint);
        bm.SetColor("_Color", paint);
        bm.SetFloat("_Smoothness", 0.6f);
        body.GetComponent<Renderer>().material = bm;

        var roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
        roof.name = "CarRoof";
        roof.transform.parent = body.transform;
        roof.transform.localScale = alongX ? new Vector3(2.2f, 0.6f, 1.7f) : new Vector3(1.7f, 0.6f, 2.2f);
        roof.transform.localPosition = new Vector3(0f, 0.75f, 0f);
        roof.GetComponent<Renderer>().material = glass;

        body.transform.parent = currentParent;
        carCount++;
    }

    // Debug: Renderern ohne gueltigen Shader melden (Error-Magenta-Quelle finden)
    static void DebugShaders()
    {
        int bad = 0;
        foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var m = r.sharedMaterial;
            if (m == null || m.shader == null || string.IsNullOrEmpty(m.shader.name))
            {
                if (bad < 20) P("ShaderFEHLT: " + r.name);
                bad++;
            }
        }
        P("ShaderFEHLT total: " + bad);
    }

    // ---------- Screenshot ----------
    static void RenderScreenshot()
    {
        try
        {
            var cam = Camera.main;
            int rendCount = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            P("Screenshot-Debug: Renderer=" + rendCount + " camAktiv=" + cam.isActiveAndEnabled +
              " skybox=" + (RenderSettings.skybox != null) + " fog=" + RenderSettings.fog +
              " pipeline=" + (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.GetType().Name : "BuiltIn") +
              " camPos=" + cam.transform.position);
            int w = 1600, h = 900;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            float prevFog = RenderSettings.fogDensity;
            RenderSettings.fogDensity = 0.0009f; // Aerail-Shots lesbar, Play behaelt 0.006
            cam.Render();
            cam.Render();
            RenderSettings.fogDensity = prevFog;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            tex.Apply();
            RenderTexture.active = active;
            cam.targetTexture = prev;
            Color mid = tex.GetPixel(w / 2, h / 2);
            Color corner = tex.GetPixel(50, 50);
            P("Screenshot-Debug: Mitte=" + mid + " Ecke=" + corner);
            File.WriteAllBytes(Path.Combine(ProjectRoot, "Screenshot.png"), tex.EncodeToPNG());
            rt.Release();
            P("Screenshot geschrieben");
        }
        catch (Exception e) { P("Screenshot-Fehler: " + e.Message); }
    }

    // Zweiter Screenshot: Spieleransicht hinter dem Charakter
    static void RenderPlayerShot()
    {
        try
        {
            var pg = GameObject.Find("Player");
            var cam = pg != null ? pg.GetComponentInChildren<Camera>() : null;
            if (cam == null) { P("PlayerShot: keine Kamera"); return; }
            int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            tex.Apply();
            RenderTexture.active = active;
            cam.targetTexture = prev;
            File.WriteAllBytes(Path.Combine(ProjectRoot, "ScreenshotPlayer.png"), tex.EncodeToPNG());
            rt.Release();
            P("PlayerShot geschrieben");
        }
        catch (Exception e) { P("PlayerShot-Fehler: " + e.Message); }
    }

    // Dritter Screenshot: Kreuzungs-Nahaufnahme zur Kontrolle (Asphalt-Flaeche, Gehweg-Kanten, Props)
    static void RenderIntersectionShot()
    {
        try
        {
            var cam = Camera.main;
            if (cam == null) { P("IntersectionShot: keine Kamera"); return; }
            Vector3 node = new Vector3(gridSpacing, 0f, gridSpacing);
            var prevPos = cam.transform.position;
            var prevRot = cam.transform.rotation;
            cam.transform.position = node + new Vector3(16f, 10f, -16f);
            cam.transform.LookAt(node + Vector3.up * 1f);
            int w = 1280, h = 720;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prevT = cam.targetTexture;
            cam.targetTexture = rt;
            float prevFog = RenderSettings.fogDensity;
            RenderSettings.fogDensity = 0.002f;
            cam.Render();
            cam.Render();
            RenderSettings.fogDensity = prevFog;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            tex.Apply();
            RenderTexture.active = active;
            cam.targetTexture = prevT;
            cam.transform.position = prevPos;
            cam.transform.rotation = prevRot;
            File.WriteAllBytes(Path.Combine(ProjectRoot, "Intersection.png"), tex.EncodeToPNG());
            rt.Release();
            P("IntersectionShot geschrieben");
        }
        catch (Exception e) { P("IntersectionShot-Fehler: " + e.Message); }
    }
}
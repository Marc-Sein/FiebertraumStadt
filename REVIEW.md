# REVIEW — FiebertraumStadt

Unity-6-Stadtgenerator (6000.7.1f1, URP 17.7.0) + spielbarer Fiebertraum-Charakter.
Ziel: prozedurale Stadt in Real-Maßen (10 m Fahrbahn, 2 m Gehweg, 1,8 m Charakter) mit
Zoning, Straßennetz aus Knoten-Graph und Fever-Ästhetik. Alle Assets aus Store-Kit
(Kenney City Kit commercial/industrial/roads) — wenig Eigenbau, viel Zusammenkleben.

## Architektur (Kurzüberblick)

- **Batch-Build:** `Assets/Editor/FebertraumBuilder.cs`. Menü `Fiebertraum/Stadt bauen`
  oder Batch: `Unity.exe -batchmode -quit -projectPath ... -executeMethod FebertraumBuilder.Build`.
  Schreibt `build-progress.txt`, `Screenshot.png`, `ScreenshotPlayer.png`, `Intersection.png`.
- **Straßennetz:** `CityNode`-Graph (`GridN=10`, `gridSpacing=70`). Kanten via `AddEdge`;
  Fahrbahnen als Mesh-Ribbons (`Ribbon()`, `RoadParams`: roadW=10, sideW=2, curbH=0.15,
  setback=1), an Kreuzungsgrenzen getrimmt (`hw=roadW/2`); Gehwege getrimmt (`hw+sideW`)
  mit 5-cm-Spalt zur Fahrbahn; Eck-Pads schließen das Gehwegnetz; Kreuzungs-Patch =
  flache Plane (y=0.02); Zebrastreifen auf allen vier Zufahrten.
- **Zoning:** `ZoneOf(bi,bj)` ring-basiert: Kern=Downtown (Skyscraper-Pool), Mittelring=
  Commercial, zwei Eck-Quartiere=Industrial, Rest=Residential. Typisierte Pools
  (`poolComm/poolInd/poolLow/poolSky`), pro Zone Dichte/Höhe/Neon/Roll via Switch in
  `BuildBlockWalls`; `BuildZoneProps` setzt zonentypische Props (Parasols/Schilder,
  Container/Schornsteine, Bänke/Mülleimer).
- **Street-Wall:** Häuser stehen an der Parcel-Line (Setback 1 m hinter Gehweg), frontal
  zur Straße; Verkantung (Z-Roll) pro Zone dosiert, danach Drop-to-Ground via Bounds
  (Gebäude steht auf Kante statt zu schweben).
- **Fever-Layer:** `FeverTilt` (Roll/Pitch/Yaw-Jitter + Float), `Neonize` (tintete Fassade,
  Guard: nur echtes URP-Lit übernehmen, sonst frisches Lit-Asset — sonst Error-Magenta),
  `PropAt` normalisiert fremde Modelle auf echte Höhen (Ampel 3,5 m, Schilder 3 m …),
  `MakeStromKasten`, Litter-Kluster, Brücken, Schornsteine.
- **Spieler:** `PlayerController` (WASD/Shift/Space/Maus, F = View-Wechsel), `DreamOrb`
  Collection + OnGUI-Counter; Spawn an zentraler Kreuzung.
- **Atmosphäre:** `FeverDreamSky.shader` (Gradient + Sun-Disc), exponentielle Fog 0.006
  (Screenshot-Render überschreibt temporär auf 0.0009), PostFX-Volume (Bloom-Threshold
  0.9, Sättigung 1.15), verlassene Autos (Primitives, random geparkt).

## Bekannte Schwachstellen / Optimierungs-Kandidaten

- **Renderer-Count ~6931** — viele Einzel-GameObjects (Props, Autos, Crosswalks, Gehweg-
  Cubes) → Kandidaten: Combine-Meshes / Static-Batching / GPU-Instancing pro Kategorie.
- **Material-Instanzen:** `Neonize` kopiert Material pro Renderer → Material-Vielfalt
  bloatet; Palette-Teilen oder Shader-Keyword-Lösung prüfen.
- **Kenney-Instanzen pro Gebäude** ohne Pooling → Instancing-Pools pro Model-Typ.
- **Batch-Build ~2 min** und Editor-Lock-Workflow (GUI muss vor Batch-Run tot sein).
- **C# 9-Limits** im Projekt (keine Struct-Field-Initializers etc.) — Code-Stil entsprechend.
- **Machine-Quirks:** UAC war disabled (`EnableLUA=0`) → Unity immer elevated + Dialog
  "Administrator Privileges Detected"; jetzt `EnableLUA=1` (wirkt ab Reboot) + Launch via
  Scheduled Task `FiebertraumUnity` (RunLevel Limited). Launch-Shortcut:
  `K:\ki\workspace\UnityFiebertraum.lnk` → `schtasks /Run /TN FiebertraumUnity`.

## Offene Ideen-Kandidaten (Ideengebung erwünscht)

- Asset-Packs statt Props-Primitive: KayKit City Builder Bits, Cenji Urban & Street Props
  Mega Pack (free), ambientCG-Beton/Asphalt-Texturen, MaHa lowpoly props.
- Kurven-Avenues via Catmull-Rom gegen den Knoten-Graph (eigene Interpolation, kein Package).
- Zoning-Marker auf Augenhöhe: Ladenschilder/Parasols direkt an der Fassade, Container am
  Straßenrand im Industriegebiet — Zonen currently nur über Höhe/Pools unterscheidbar.
- Verkehr: AI-Traffic oder mehr stationäre Autos; Nacht-Zyklus; Wetter.
- Code-Splitting: Builder in Module (Roads/Zoning/Props/Fever) + datengetriebene
  Zoning-Konfig statt Switch-Static.
- Kreuzungs-Design: Ampel-Schaltung, Stop-Lines, Rundwege.

## Wie ausführen

1. Projekt in Unity 6 öffnen (oder Shortcut `UnityFiebertraum.lnk`).
2. Menü `Fiebertraum → Stadt bauen` (oder Batch-Commando oben).
3. Play: WASD bewegen, Shift sprinten, Space springen, Maus umschauen, F = View-Wechsel.

Verifikation je Build: `build-progress.txt` (Zoning-Pools, Knoten, Renderer-Count),
`Intersection.png` (Kreuzungs-Kontrolle), Pixel-Checks gegen Error-Magenta (255,0,255).
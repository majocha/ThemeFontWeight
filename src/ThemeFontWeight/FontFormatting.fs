namespace ThemeFontWeight

open System.Windows
open System.Windows.Media
open Microsoft.VisualStudio.Text.Formatting

type UsedWeight =
    { Requested: int
      Shown: int
      Synthetic: bool }

    member this.IsExact = this.Requested = this.Shown && not this.Synthetic

module FontFormatting =
    let relativeWeight (selected: FontWeight) (original: FontWeight) =
        original.ToOpenTypeWeight() + selected.ToOpenTypeWeight() - FontWeights.Normal.ToOpenTypeWeight()
        |> max 100
        |> min 900
        |> FontWeight.FromOpenTypeWeight

    let private withTypefaceWeight weight (typeface: Typeface) (properties: TextFormattingRunProperties) =
        // IsBold=false forces weight 400 during VS's format merge, even with a weighted Typeface.
        let properties = properties.ClearBold()
        let weighted =
            Typeface(typeface.FontFamily, typeface.Style, weight, typeface.Stretch)

        if not properties.TypefaceEmpty && properties.Typeface.Equals weighted then
            properties
        else
            properties.SetTypeface weighted

    let shiftDefault selected (properties: TextFormattingRunProperties) =
        withTypefaceWeight (relativeWeight selected properties.Typeface.Weight) properties.Typeface properties

    let shiftClassification selected (effective: TextFormattingRunProperties) (properties: TextFormattingRunProperties) =
        if properties.TypefaceEmpty && properties.BoldEmpty then
            properties
        else
            withTypefaceWeight (relativeWeight selected effective.Typeface.Weight) effective.Typeface properties

    // If the font does not have the weight, WPF uses the nearest weight or makes a synthetic bold.
    // Returns the weight that WPF shows and whether it is synthetic, or None if WPF finds no font face.
    let renderedWeight (typeface: Typeface) =
        match typeface.TryGetGlyphTypeface() with
        | true, glyph ->
            Some(glyph.Weight.ToOpenTypeWeight(), glyph.StyleSimulations.HasFlag StyleSimulations.BoldSimulation)
        | false, _ -> None

    let isWeightAvailable (typeface: Typeface) =
        match renderedWeight typeface with
        | Some(rendered, synthetic) -> rendered = typeface.Weight.ToOpenTypeWeight() && not synthetic
        | None -> true

    // The weights that the font family has, for example [400; 700] for Consolas.
    let availableWeights (family: FontFamily) =
        family.FamilyTypefaces |> Seq.map (fun face -> face.Weight.ToOpenTypeWeight()) |> Seq.distinct |> Seq.sort |> Seq.toList

    let shownWeightText (typeface: Typeface) =
        match renderedWeight typeface with
        | Some(rendered, true) -> $"weight {rendered} with synthetic bold"
        | Some(rendered, false) -> $"weight {rendered}"
        | None -> "another weight"

    let unsupportedWeightMessage (typeface: Typeface) =
        if isWeightAvailable typeface then
            None
        else
            Some(
                $"The editor font '{typeface.FontFamily.Source}' does not have weight {typeface.Weight.ToOpenTypeWeight()}. "
                + $"Visual Studio shows {shownWeightText typeface}. Select a font with more weights, for example "
                + "Cascadia Mono or JetBrains Mono, in Tools > Options > Environment > Fonts and Colors."
            )

    // The weight that the extension asks for and the weight that WPF shows for it.
    let usedWeight (family: FontFamily) (weight: FontWeight) =
        let requested = weight.ToOpenTypeWeight()

        match renderedWeight (Typeface(family, FontStyles.Normal, weight, FontStretches.Normal)) with
        | Some(shown, synthetic) -> { Requested = requested; Shown = shown; Synthetic = synthetic }
        | None -> { Requested = requested; Shown = requested; Synthetic = false }

    // The weights of regular and bold text for a setting. Bold moves by the same amount as regular.
    let usedWeights (family: FontFamily) (selected: EditorFontWeight) =
        let shift = FontWeight.FromOpenTypeWeight(int selected)
        usedWeight family (relativeWeight shift FontWeights.Normal), usedWeight family (relativeWeight shift FontWeights.Bold)

    let private sameTypeface (a: Typeface) (b: Typeface) =
        a.FontFamily.Equals b.FontFamily && a.Style = b.Style && a.Weight = b.Weight && a.Stretch = b.Stretch

    // VS returns new property objects on every read, so reference equality cannot detect changes.
    let sameWeightFormat (a: TextFormattingRunProperties) (b: TextFormattingRunProperties) =
        a.TypefaceEmpty = b.TypefaceEmpty
        && (a.TypefaceEmpty || sameTypeface a.Typeface b.Typeface)
        && a.BoldEmpty = b.BoldEmpty
        && (a.BoldEmpty || a.Bold = b.Bold)

    let restoreOwnedWeight
        (original: TextFormattingRunProperties)
        (applied: TextFormattingRunProperties)
        (current: TextFormattingRunProperties)
        =
        // Other extensions may update colors while retaining our weighted typeface.
        if sameWeightFormat current applied then
            let restored =
                if original.TypefaceEmpty then current.ClearTypeface()
                else current.SetTypeface original.Typeface

            if original.BoldEmpty then restored.ClearBold() else restored.SetBold original.Bold
        else
            current

type internal FormatBaseline(original: TextFormattingRunProperties, effective: TextFormattingRunProperties) =
    member val Original = original with get, set
    member val Effective = effective with get, set
    member val Applied = original with get, set

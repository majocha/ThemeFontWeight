namespace ThemeFontWeight

open System
open System.Windows
open System.Windows.Controls
open System.Windows.Controls.Primitives
open System.Windows.Media
open Microsoft.VisualStudio
open Microsoft.VisualStudio.Imaging
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.Text.Classification
open Microsoft.VisualStudio.Utilities.UnifiedSettings

// The settings page shows this preview above the settings of the Theme Font Weight category.
// registration.json refers to the factory GUID and element ID ("previewUIFactory").
module internal PreviewIdentity =
    [<Literal>]
    let FactoryGuid = Policy.PreviewFactoryGuid

    [<Literal>]
    let ElementId = Policy.PreviewElementId

    let factoryGuid = Guid FactoryGuid

type internal FontPreview(reader: ISettingsReader, formatMap: IClassificationFormatMap) as this =
    inherit StackPanel()

    let mutable subscriptions: IDisposable list = []
    let mutable shown = None

    let text (value: string) =
        TextBlock(Text = value, TextWrapping = TextWrapping.Wrap)

    let sample (family: FontFamily) size weight color (value: string) =
        TextBlock(
            Text = value,
            FontFamily = family,
            FontSize = size,
            FontWeight = weight,
            Foreground = SolidColorBrush(color),
            TextTrimming = TextTrimming.CharacterEllipsis
        )

    let statusLine moniker (message: string) =
        // A DockPanel gives the text a limited width, so long messages wrap in a narrow Options pane.
        let line = DockPanel(Margin = Thickness(0.0, 4.0, 0.0, 0.0))
        let icon = CrispImage(Moniker = moniker, Width = 16.0, Height = 16.0, Margin = Thickness(0.0, 0.0, 6.0, 0.0))
        icon.VerticalAlignment <- VerticalAlignment.Top
        DockPanel.SetDock(icon, Dock.Left)
        line.Children.Add(icon) |> ignore
        line.Children.Add(text message) |> ignore
        line

    // For example "Regular text: 300", or "Regular text: 600. The font has no 500."
    let weightLine name (used: UsedWeight) =
        if used.IsExact then
            statusLine KnownMonikers.StatusOK $"{name}: {used.Shown}"
        else
            let shown = if used.Synthetic then $"{used.Shown} with synthetic bold" else string used.Shown
            statusLine KnownMonikers.StatusWarning $"{name}: {shown}. The font has no {used.Requested}."

    // The white sample is the light theme and the dark sample is the dark theme, so they have no titles.
    let themePanel background foreground (family: FontFamily) size (selected: EditorFontWeight) =
        let regular, bold = FontFormatting.usedWeights family selected
        let code = StackPanel()
        code.Children.Add(sample family size (FontWeight.FromOpenTypeWeight regular.Requested) foreground "let total = sum prices")
        |> ignore
        code.Children.Add(sample family size (FontWeight.FromOpenTypeWeight bold.Requested) foreground "type Order (bold)")
        |> ignore

        let panel = StackPanel(Margin = Thickness(0.0, 0.0, 12.0, 0.0))
        panel.Children.Add(
            Border(
                Background = SolidColorBrush(background),
                // A gray edge keeps each sample visible on light and dark Options pages.
                BorderBrush = SolidColorBrush(Color.FromArgb(0x80uy, 0x80uy, 0x80uy, 0x80uy)),
                BorderThickness = Thickness(1.0),
                Padding = Thickness(10.0, 8.0, 10.0, 8.0),
                CornerRadius = CornerRadius(4.0),
                Child = code
            )
        )
        |> ignore

        panel.Children.Add(weightLine "Regular text" regular) |> ignore
        panel.Children.Add(weightLine "Bold text" bold) |> ignore
        panel

    let refresh () =
        let editor = formatMap.DefaultTextProperties
        let family = editor.Typeface.FontFamily
        let size = editor.FontRenderingEmSize
        let settings = Settings.read reader
        let state = Some(family.Source, size, settings)

        // Our own editor changes also change the format map. Draw again only if something is different.
        if state <> shown then
            shown <- state
            this.Children.Clear()
            let weights = FontFormatting.availableWeights family |> List.map string |> String.concat ", "
            // WPF sizes are in 1/96 inch. Fonts and Colors shows points in steps of 0.5.
            let points = Math.Round(size * 72.0 / 96.0 * 2.0, MidpointRounding.AwayFromZero) / 2.0

            this.Children.Add(text $"Editor font: {family.Source}, {points} pt. Weights in this font: {weights}.")
            |> ignore

            match settings with
            | Error message -> this.Children.Add(statusLine KnownMonikers.StatusError message) |> ignore
            | Ok settings ->
                let themes = UniformGrid(Columns = 2, Margin = Thickness(0.0, 8.0, 0.0, 0.0))
                themes.Children.Add(themePanel Colors.White (Color.FromRgb(0x1Euy, 0x1Euy, 0x1Euy)) family size settings.Light)
                |> ignore
                themes.Children.Add(themePanel (Color.FromRgb(0x1Euy, 0x1Euy, 0x1Euy)) (Color.FromRgb(0xDCuy, 0xDCuy, 0xDCuy)) family size settings.Dark)
                |> ignore
                this.Children.Add(themes) |> ignore

    // The settings page template puts a "Preview:" label above the preview. Hide it to save space.
    // If a later Visual Studio does not have the label, nothing changes.
    let hidePreviewLabel () =
        let rec search (node: DependencyObject) =
            match node with
            | null -> ()
            | :? Control as control when not (isNull control.Template) ->
                match control.Template.FindName("PART_PreviewLabel", control) with
                | :? UIElement as label -> label.Visibility <- Visibility.Collapsed
                | _ -> search (VisualTreeHelper.GetParent node)
            | _ -> search (VisualTreeHelper.GetParent node)

        search (VisualTreeHelper.GetParent this)

    let unsubscribe () =
        for subscription in subscriptions do
            subscription.Dispose()

        subscriptions <- []

    let subscribe () =
        if subscriptions.IsEmpty then
            // Events can come on a background thread. The preview changes only on the UI thread.
            let update () =
                this.Dispatcher.BeginInvoke(Action(fun () -> if this.IsLoaded then refresh ())) |> ignore

            let mappingChanged = EventHandler<EventArgs>(fun _ _ -> update ())
            formatMap.ClassificationFormatMappingChanged.AddHandler mappingChanged

            subscriptions <-
                [ reader.SubscribeToChanges(Action<SettingsUpdate>(fun _ -> update ()), [| Policy.LightSetting; Policy.DarkSetting |])
                  { new IDisposable with
                      member _.Dispose() =
                          formatMap.ClassificationFormatMappingChanged.RemoveHandler mappingChanged } ]

            refresh ()

    do
        this.Margin <- Thickness(0.0, 4.0, 0.0, 4.0)
        // Draw now, so that the settings page measures the final height. A later change of height
        // makes the page jump while you scroll.
        refresh ()
        this.Loaded.Add(fun _ ->
            hidePreviewLabel ()
            subscribe ())
        this.Unloaded.Add(fun _ -> unsubscribe ())

type internal FontPreviewElement(create: unit -> FrameworkElement) =
    let mutable element: FrameworkElement = null

    let get () =
        if isNull element then
            element <- create ()

        element

    interface IVsUIElement with
        member _.get_DataSource(dataSource: byref<IVsUISimpleDataSource>) =
            dataSource <- null
            VSConstants.S_OK

        // The settings page gives its own view model. The preview reads the settings itself.
        member _.put_DataSource(_dataSource: IVsUISimpleDataSource) = VSConstants.S_OK
        member _.TranslateAccelerator(_accelerator: IVsUIAccelerator) = VSConstants.S_FALSE

        member this.GetUIObject(uiObject: byref<obj>) =
            uiObject <- box this
            VSConstants.S_OK

    interface IVsUIWpfElement with
        member _.CreateFrameworkElement(result: byref<obj>) =
            result <- box (get ())
            VSConstants.S_OK

        member _.GetFrameworkElement(result: byref<obj>) =
            result <- box (get ())
            VSConstants.S_OK

// The settings page asks for a new element each time it shows the category.
type internal FontPreviewFactory(reader: ISettingsReader, formatMap: IClassificationFormatMap) =
    interface IVsUIFactory with
        member _.CreateUIElement(factory: byref<Guid>, elementId: uint32, element: byref<IVsUIElement>) =
            if factory = PreviewIdentity.factoryGuid && elementId = PreviewIdentity.ElementId then
                element <- FontPreviewElement(fun () -> FontPreview(reader, formatMap))
                VSConstants.S_OK
            else
                element <- null
                VSConstants.E_INVALIDARG

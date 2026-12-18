namespace ThemeFontWeight

open System
open System.Runtime.InteropServices
open System.Threading
open System.Threading.Tasks
open Microsoft.Internal.VisualStudio.PlatformUI
open Microsoft.VisualStudio
open Microsoft.VisualStudio.ComponentModelHost
open Microsoft.VisualStudio.Shell
open Microsoft.VisualStudio.Shell.Interop
open Microsoft.VisualStudio.Text.Classification

module internal PackageIdentity =
    [<Literal>]
    let Guid = "89a14773-bca2-4e64-bf7e-042c93a72c09"

[<Guid(PackageIdentity.Guid)>]
[<PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)>]
[<ProvideSettingsManifest>]
// Visual Studio loads the package when the settings page asks for the preview factory.
[<ProvideUIProvider(PreviewIdentity.FactoryGuid, "Theme Font Weight preview", PackageIdentity.Guid)>]
type FontWeightPackage() =
    inherit AsyncPackage()

    override this.InitializeAsync(cancellationToken: CancellationToken, _progress: IProgress<ServiceProgressData>) : Task =
        let jtf = this.JoinableTaskFactory

        task {
            // Get the settings reader before the factory exists, so that the preview can draw immediately.
            let! service = AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof<SComponentModel>)
            let componentModel = service :?> IComponentModel
            let! reader = componentModel.GetService<SettingsService>().GetReaderAsync()
            do! jtf.SwitchToMainThreadAsync(cancellationToken)

            let formatMap =
                componentModel.GetService<IClassificationFormatMapService>().GetClassificationFormatMap("text")

            match ServiceProvider.GlobalProvider.GetService(typeof<SVsUIFactory>) with
            | :? IVsRegisterUIFactories as registrar ->
                let mutable factory = PreviewIdentity.factoryGuid

                registrar.RegisterUIFactory(&factory, FontPreviewFactory(reader, formatMap))
                |> ErrorHandler.ThrowOnFailure
                |> ignore
            | _ -> ActivityLog.LogError("Theme Font Weight", "Cannot register the settings preview.") |> ignore
        }
        :> Task

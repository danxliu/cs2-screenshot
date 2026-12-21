using Cs2Shot.Cli.Commands;
using Spectre.Console.Cli;

var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("cs2shot");
    config.AddCommand<RenderCommand>("render")
        .WithDescription("Render a single headless CS2 screenshot from map/pose or demo parameters.");
    config.AddCommand<BatchCommand>("batch")
        .WithDescription("Render a JSONL batch of screenshots, reusing warm GPU map scenes.");
    config.AddCommand<BundleCommand>("bundle")
        .WithDescription("Extract a minimal decoupled asset bundle for one or more CS2 maps.");
    config.AddCommand<MapsCommand>("maps")
        .WithDescription("List available map VPKs in the CS2 directory or bundle.");
    config.AddCommand<DecodeCrosshairCommand>("decode-crosshair")
        .WithDescription("Decode a current CS2 (CS...) crosshair share code to JSON.");
    config.AddCommand<InspectDemoCommand>("inspect-demo")
        .WithDescription("Print a demo summary or a selected gameplay snapshot as JSON.");
    config.AddCommand<DiffImagesCommand>("diff")
        .WithDescription("Compare two screenshots (MAE, RMSE, PSNR, SSIM + optional heatmap).");
    config.AddCommand<FindAssetsCommand>("find-assets")
        .WithDescription("Search entries inside CS2 pak01_dir.vpk.");
});

return await app.RunAsync(args);

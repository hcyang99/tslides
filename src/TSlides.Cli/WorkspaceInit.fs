// SPDX-License-Identifier: MIT OR Apache-2.0

module internal WorkspaceInit

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open TSlides

let stage directory =
    let package = AppContext.BaseDirectory
    let copy source relative =
        let destination = Path.Combine(directory, relative)
        Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
        use input = File.OpenRead source
        use output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write)
        input.CopyTo output

    for name in [ ".gitignore"; "README.md"; "talk.tslides.tex" ] do
        copy (Path.Combine(package, "starter", name)) name
    for name in [ "authoring.md"; "setup.md" ] do
        let relative = Path.Combine("docs", name)
        copy (Path.Combine(package, relative)) relative
    for name in [ "tslides-manifest-v1.schema.json"; "tslides-template-v1.schema.json" ] do
        copy (Path.Combine(package, "schemas", name)) (".tslides/schemas/" + name)

    let template = "templates/default/template.json"
    let bundled = Path.Combine(package, "templates", "default")
    for source in Directory.EnumerateFiles(bundled, "*", SearchOption.AllDirectories) do
        copy source (Path.GetRelativePath(package, source))
    if not (File.Exists(Path.Combine(directory, template))) then
        invalidOp $"The CLI installation is missing '{template}'."

    let manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(package, "starter", Manifest.defaultName))).AsObject()
    manifest.Insert(0, "$schema", JsonValue.Create(".tslides/schemas/tslides-manifest-v1.schema.json"))
    manifest["template"] <- JsonValue.Create(template)
    let json = manifest.ToJsonString(JsonSerializerOptions(WriteIndented = true))
    File.WriteAllText(Path.Combine(directory, Manifest.defaultName), json + "\n")

// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Threading

module Toolchain =
    exception JobError of string

    let private isExecutable (path: string) =
        if String.IsNullOrWhiteSpace path || not (File.Exists path) || Directory.Exists path then false
        elif OperatingSystem.IsWindows() then true
        else
            try
                let executeBits = UnixFileMode.UserExecute ||| UnixFileMode.GroupExecute ||| UnixFileMode.OtherExecute
                (int (File.GetUnixFileMode path) &&& int executeBits) <> 0
            with _ -> false

    let private toolExtensions () =
        if OperatingSystem.IsWindows() then
            let raw = Environment.GetEnvironmentVariable "PATHEXT"
            let extensions = if String.IsNullOrWhiteSpace raw then ".COM;.EXE;.BAT;.CMD" else raw
            extensions.Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
            |> Array.map (fun extension -> if extension.StartsWith(".") then extension else "." + extension)
        else
            [| "" |]

    let private resolvedTools = ConcurrentDictionary<string, string>(StringComparer.Ordinal)

    let private findOnPath (name: string) =
        let pathValue = Environment.GetEnvironmentVariable "PATH" |> Option.ofObj |> Option.defaultValue ""
        let pathExt = Environment.GetEnvironmentVariable "PATHEXT" |> Option.ofObj |> Option.defaultValue ""
        let cacheKey = name + "\u0000" + pathValue + "\u0000" + pathExt
        let cached =
            match resolvedTools.TryGetValue cacheKey with
            | true, path when isExecutable path -> Some path
            | true, _ ->
                resolvedTools.TryRemove cacheKey |> ignore
                None
            | _ -> None
        cached
        |> Option.orElseWith (fun () ->
            let extensions = toolExtensions ()
            let candidates =
                pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                |> Seq.collect (fun rawDirectory ->
                    let directory = rawDirectory.Trim().Trim('"')
                    let directory =
                        try Path.GetFullPath(if String.IsNullOrWhiteSpace directory then "." else directory)
                        with _ -> directory
                    let names =
                        if OperatingSystem.IsWindows() then
                            if Path.HasExtension name then
                                seq {
                                    yield name
                                    for extension in extensions do
                                        if not (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) then
                                            yield name + extension
                                }
                            else
                                seq {
                                    for extension in extensions do yield name + extension
                                    yield name
                                }
                        else
                            [ name ]
                    names
                    |> Seq.choose (fun candidate ->
                        try Some(Path.Combine(directory, candidate)) with _ -> None))
                |> Seq.distinct
            match candidates |> Seq.tryFind isExecutable with
            | Some path ->
                resolvedTools.TryAdd(cacheKey, path) |> ignore
                Some path
            | None -> None)

    let resolveTool (name: string) =
        if String.IsNullOrWhiteSpace name then raise (JobError "An executable name is required.")
        if Path.IsPathRooted name then
            if isExecutable name then name
            else raise (JobError $"Executable '{name}' was not found.")
        else
            match findOnPath name with
            | Some path -> path
            | None -> raise (JobError $"Required tool '{name}' was not found on PATH. Install '{name}' and make sure it is available on PATH.")

    let createPrivateDirectory (path: string) =
        if OperatingSystem.IsWindows() then
            Directory.CreateDirectory path
        else
            let mode = UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
            Directory.CreateDirectory(path, mode)

    let copyDirectory source target =
        Directory.CreateDirectory target |> ignore
        if Directory.Exists source then
            let options = EnumerationOptions(RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint)
            for file in Directory.EnumerateFiles(source, "*", options) do
                let destination = Path.Combine(target, Path.GetRelativePath(source, file))
                Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
                File.Copy(file, destination, true)

    let private childPath (executable: string) =
        let directory = Path.GetDirectoryName executable
        let entries =
            if OperatingSystem.IsWindows() then
                let windows = Environment.GetFolderPath Environment.SpecialFolder.Windows
                [ if not (String.IsNullOrWhiteSpace directory) then directory
                  if not (String.IsNullOrWhiteSpace windows) then Path.Combine(windows, "System32")
                  if not (String.IsNullOrWhiteSpace windows) then windows ]
            else
                [ if not (String.IsNullOrWhiteSpace directory) then directory
                  "/usr/local/bin"; "/usr/bin"; "/bin" ]
        entries
        |> List.filter (not << String.IsNullOrWhiteSpace)
        |> List.distinct
        |> String.concat (string Path.PathSeparator)

    let private prepareEnvironment (start: ProcessStartInfo) (directory: string) (executable: string) (environment: (string * string) list) =
        let targetDirectory = Path.GetFullPath directory
        start.Environment.Clear()
        start.Environment["PATH"] <- childPath executable
        start.Environment["HOME"] <- targetDirectory
        start.Environment["TEMP"] <- targetDirectory
        start.Environment["TMP"] <- targetDirectory
        start.Environment["TMPDIR"] <- targetDirectory
        start.Environment["LC_ALL"] <- "C"
        if OperatingSystem.IsWindows() then
            start.Environment["USERPROFILE"] <- targetDirectory
            start.Environment["APPDATA"] <- targetDirectory
            start.Environment["LOCALAPPDATA"] <- targetDirectory
            let windows = Environment.GetFolderPath Environment.SpecialFolder.Windows
            if not (String.IsNullOrWhiteSpace windows) then
                start.Environment["SystemRoot"] <- windows
                start.Environment["WINDIR"] <- windows
                let root = Path.GetPathRoot windows
                if not (String.IsNullOrWhiteSpace root) then
                    start.Environment["SystemDrive"] <- root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                let command = Path.Combine(windows, "System32", "cmd.exe")
                if File.Exists command then start.Environment["ComSpec"] <- command
            let setFolder name folder =
                let value = Environment.GetFolderPath folder
                if not (String.IsNullOrWhiteSpace value) then start.Environment[name] <- value
            setFolder "ProgramData" Environment.SpecialFolder.CommonApplicationData
            setFolder "ProgramFiles" Environment.SpecialFolder.ProgramFiles
            setFolder "ProgramFiles(x86)" Environment.SpecialFolder.ProgramFilesX86
            setFolder "CommonProgramFiles" Environment.SpecialFolder.CommonProgramFiles
            start.Environment["OS"] <- "Windows_NT"
            start.Environment["NUMBER_OF_PROCESSORS"] <- string Environment.ProcessorCount
            let architecture =
                match RuntimeInformation.ProcessArchitecture with
                | Architecture.X64 -> "AMD64"
                | Architecture.X86 -> "x86"
                | Architecture.Arm64 -> "ARM64"
                | Architecture.Arm -> "ARM"
                | architecture -> architecture.ToString().ToUpperInvariant()
            start.Environment["PROCESSOR_ARCHITECTURE"] <- architecture
        for key, value in environment do start.Environment[key] <- value

    let private runCommandIn workingDirectory directory environment program arguments =
        let executable = resolveTool program
        let start = ProcessStartInfo(executable, WorkingDirectory = workingDirectory, UseShellExecute = false,
                                     RedirectStandardOutput = true, RedirectStandardError = true)
        prepareEnvironment start directory executable environment
        for argument in arguments do start.ArgumentList.Add argument
        let child =
            try Process.Start start
            with
            | :? ComponentModel.Win32Exception as error -> raise (JobError $"{program}: {error.Message}")
            | :? IOException as error -> raise (JobError $"{program}: {error.Message}")
        use child = child
        let capture (reader: StreamReader) = task {
            let buffer = Array.zeroCreate<char> 4096
            let result = StringBuilder()
            let mutable count = 1
            while count > 0 do
                let! read = reader.ReadAsync(buffer.AsMemory())
                count <- read
                result.Append(buffer, 0, count) |> ignore
                if result.Length > 32768 then result.Remove(0, result.Length - 32768) |> ignore
            return result.ToString()
        }
        let stdout, stderr = capture child.StandardOutput, capture child.StandardError
        if not (child.WaitForExit 60000) then
            child.Kill(true)
            child.WaitForExit()
            raise (JobError $"{program}: exceeded the 60 second time limit.")
        child.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult()

    let internal runCommand directory environment program arguments =
        runCommandIn directory directory environment program arguments

    let parsedOutputEnvironment = [ "LC_ALL", "C" ]
    let popplerEnvironment = parsedOutputEnvironment

    let internal runIn workingDirectory directory environment program arguments =
        let status, stdout, stderr = runCommandIn workingDirectory directory environment program arguments
        if status <> 0 then
            let output = stdout + stderr
            let lines = output.Split('\n') |> Array.rev |> Array.truncate 22 |> Array.rev
            let tail = String.Join('\n', lines).Trim()
            raise (JobError $"{program} exited with status {status}.\n{tail}")
        stdout + stderr

    let run directory environment program arguments =
        runIn directory directory environment program arguments

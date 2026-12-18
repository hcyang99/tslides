// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Collections.Generic
open System.IO
open System.Text
open System.Text.RegularExpressions

module Parser =
    let private idPattern = Regex(@"\A[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant)
    let private mathNames =
        ("alpha beta gamma delta epsilon varepsilon zeta eta theta vartheta iota kappa lambda mu nu xi omicron pi varpi rho varrho sigma varsigma tau upsilon phi varphi chi psi omega " +
         "Gamma Delta Theta Lambda Xi Pi Sigma Upsilon Phi Psi Omega sum prod int iint iiint oint infty cdot times div pm mp le leq ge geq ne neq approx sim equiv " +
         "to rightarrow leftarrow leftrightarrow mapsto partial nabla ell hbar forall exists in notin subset subseteq cup cap emptyset ldots cdots vdots ddots " +
         "sin cos tan log ln exp lim max min det gcd lvert rvert vert Vert langle rangle lceil rceil lfloor rfloor quad qquad " +
         "limits nolimits displaystyle textstyle scriptstyle thinspace negthinspace").Split(' ') |> Set.ofArray
    let private mathUnary = set [ "sqrt"; "mathrm"; "mathbf"; "mathit"; "mathsf"; "mathtt"; "mathcal"; "mathbb"; "hat"; "widehat"; "bar"; "overline"; "underline"; "vec"; "dot"; "ddot"; "tilde"; "widetilde"; "operatorname" ]
    let private mathEnvs = set [ "matrix"; "pmatrix"; "bmatrix"; "Bmatrix"; "vmatrix"; "Vmatrix"; "smallmatrix"; "aligned"; "gathered"; "cases" ]
    let private isName c = Char.IsAsciiLetter c

    type private Reader(file: string, source: string) =
        let mutable position = 0
        let mutable element = "deck"
        let lineStarts =
            [| yield 0
               for i in 0 .. source.Length - 1 do
                   if source[i] = '\n' then yield i + 1 |]
        member _.Position with get() = position and set value = position <- value
        member _.Element with get() = element and set value = element <- value
        member _.End = position = source.Length
        member _.Peek = if position < source.Length then source[position] else '\000'
        member _.Starts(value: string) = source.AsSpan(position).StartsWith(value.AsSpan(), StringComparison.Ordinal)
        member _.At =
            let exact = Array.BinarySearch(lineStarts, position)
            let line = if exact < 0 then ~~~exact - 1 else exact
            { File = file; Line = line + 1; Column = position - lineStarts[line] + 1 }
        member this.Fail message = Diagnostics.fail "syntax" this.At element message
        member this.Take() =
            if this.End then this.Fail "Unexpected end of input."
            let c = source[position]
            position <- position + 1
            c
        member _.Slice(start: int) = source.Substring(start, position - start)
        member this.Comment() =
            while not this.End && this.Take() <> '\n' do ()
        member this.Skip() =
            while not this.End && (Char.IsWhiteSpace this.Peek || this.Peek = '%') do
                if this.Peek = '%' then this.Comment() else this.Take() |> ignore
        member this.Expect(c: char) =
            if this.Peek <> c then this.Fail $"Expected '{c}'."
            this.Take() |> ignore
        member this.Name() =
            let start = position
            while isName this.Peek do this.Take() |> ignore
            this.Slice start
        member this.Command() =
            this.Expect '\\'
            if isName this.Peek then this.Name() else string (this.Take())
        member this.Literal() =
            this.Skip()
            this.Expect '{'
            let start = position
            while not this.End && this.Peek <> '}' do
                if this.Peek = '{' then this.Fail "Unexpected '{' in a literal value."
                this.Take() |> ignore
            let value = this.Slice start
            this.Expect '}'
            value
        member this.Options(allowed: string list) =
            this.Skip()
            let values = Dictionary<string, string>()
            if this.Peek = '[' then
                this.Take() |> ignore
                this.Skip()
                if this.Peek <> ']' then
                    let mutable more = true
                    while more do
                        this.Skip()
                        let key = this.Name()
                        if key = "" then this.Fail "Expected an option name."
                        this.Skip()
                        this.Expect '='
                        this.Skip()
                        let value =
                            if this.Peek = '{' then this.Literal()
                            else
                                let start = position
                                while not this.End && this.Peek <> ',' && this.Peek <> ']' do this.Take() |> ignore
                                (this.Slice start).Trim()
                        if key = "id" && idPattern.IsMatch value && List.contains key allowed then element <- value
                        if not (values.TryAdd(key, value)) then this.Fail $"Repeated option '{key}'."
                        this.Skip()
                        more <- this.Peek = ','
                        if more then this.Take() |> ignore
                this.Expect ']'
            for key in values.Keys do
                if not (List.contains key allowed) then this.Fail $"Unknown option '{key}'."
            values
        member this.Preview() =
            this.Skip()
            let start = position
            let kind =
                if this.Peek <> '\\' then ""
                else
                    let command = this.Command()
                    if command = "begin" || command = "end" then $"{command}:{this.Literal()}" else command
            position <- start
            kind
        member this.Require(command: string) =
            this.Skip()
            if this.Preview() <> command then this.Fail $"Expected '{command}'."
            let name = this.Command()
            if name = "begin" || name = "end" then this.Literal() |> ignore

    let private value key fallback (options: Dictionary<string, string>) =
        match options.TryGetValue key with true, v -> v | _ -> fallback

    let private number (r: Reader) (key: string) maxValue fallback options =
        match Int32.TryParse(value key fallback options, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
        | true, n when n >= 1 && n <= maxValue -> n
        | _ -> r.Fail $"'{key}' must be an integer in 1–{maxValue}."

    let private displayMath (r: Reader) =
        let start = r.Position
        let delimiter (reader: Reader) =
            reader.Skip()
            if reader.Peek = '\\' then
                let name = reader.Command()
                if not (Set.contains name (set [ "{"; "}"; "|"; "lvert"; "rvert"; "vert"; "Vert"; "langle"; "rangle"; "lceil"; "rceil"; "lfloor"; "rfloor" ])) then
                    reader.Fail $"Invalid math delimiter '\\{name}'."
            elif "().[]|/<>".Contains(reader.Peek) then reader.Take() |> ignore
            else reader.Fail "Expected a math delimiter."
        let rec sequence stop grid depth =
            if depth > 64 then r.Fail "Math is nested too deeply."
            r.Skip()
            let atEnd() =
                if stop = "}" || stop = "]" then r.Peek = stop[0]
                elif stop = "right" then r.Starts "\\right" && r.Preview() = "right"
                else r.Starts "\\end" && r.Preview() = $"end:{stop}"
            while not (atEnd()) do
                atom grid depth
                r.Skip()
            if stop = "}" || stop = "]" then r.Take() |> ignore
            elif stop = "right" then
                r.Require "right"
                delimiter r
            else r.Require $"end:{stop}"
        and group grid depth =
            r.Skip()
            r.Expect '{'
            sequence "}" grid (depth + 1)
        and atom grid depth =
            if depth > 64 then r.Fail "Math is nested too deeply."
            match r.Peek with
            | '{' -> group grid depth
            | '^' | '_' ->
                r.Take() |> ignore
                r.Skip()
                if r.Peek = '^' || r.Peek = '_' then r.Fail "A script requires a math argument."
                atom grid (depth + 1)
            | '&' when grid -> r.Take() |> ignore
            | '\\' ->
                let name = r.Command()
                match name with
                | "frac" | "dfrac" | "tfrac" | "binom" ->
                    group grid depth
                    group grid depth
                | "left" ->
                    delimiter r
                    sequence "right" grid (depth + 1)
                | "begin" ->
                    let env = r.Literal()
                    if not (mathEnvs.Contains env) then r.Fail $"Unknown math environment '{env}'."
                    sequence env true (depth + 1)
                | "middle" -> delimiter r
                | "\\" when grid -> ()
                | name when mathUnary.Contains name ->
                    r.Skip()
                    if name = "sqrt" && r.Peek = '[' then
                        r.Take() |> ignore
                        sequence "]" grid (depth + 1)
                    group grid depth
                | name when mathNames.Contains name || [ ","; ";"; ":"; "!"; " "; "{"; "}"; "|"; "%"; "#" ] |> List.contains name -> ()
                | _ -> r.Fail $"Unknown or misplaced math command '\\{name}'."
            | c when Char.IsLetterOrDigit c || "+-=*/()[]<>|.,:;!?′'−×÷≤≥≠±∞∑∫√".Contains c -> r.Take() |> ignore
            | _ -> r.Fail "Invalid character or missing argument in math."
        sequence "equation" false 0
        let raw = r.Slice(start)
        let index = raw.LastIndexOf("\\end", StringComparison.Ordinal)
        if index < 0 then r.Fail "Equation is missing its end marker."
        let result = raw.Substring(0, index).Trim()
        if String.IsNullOrEmpty result then r.Fail "Math cannot be empty."
        result

    type private MathClass = Ordinary | Opening | Closing | Binary | Relation | Function | Space

    let private inlineSymbols =
        [ "alpha", "α"; "beta", "β"; "gamma", "γ"; "delta", "δ"; "epsilon", "ϵ"; "varepsilon", "ε"
          "zeta", "ζ"; "eta", "η"; "theta", "θ"; "vartheta", "ϑ"; "iota", "ι"; "kappa", "κ"
          "lambda", "λ"; "mu", "μ"; "nu", "ν"; "xi", "ξ"; "omicron", "ο"; "pi", "π"; "varpi", "ϖ"
          "rho", "ρ"; "varrho", "ϱ"; "sigma", "σ"; "varsigma", "ς"; "tau", "τ"; "upsilon", "υ"
          "phi", "ϕ"; "varphi", "φ"; "chi", "χ"; "psi", "ψ"; "omega", "ω"
          "Gamma", "Γ"; "Delta", "Δ"; "Theta", "Θ"; "Lambda", "Λ"; "Xi", "Ξ"; "Pi", "Π"
          "Sigma", "Σ"; "Upsilon", "Υ"; "Phi", "Φ"; "Psi", "Ψ"; "Omega", "Ω"
          "infty", "∞"; "cdot", "⋅"; "times", "×"; "div", "÷"; "pm", "±"; "mp", "∓"
          "le", "≤"; "leq", "≤"; "ge", "≥"; "geq", "≥"; "ne", "≠"; "neq", "≠"
          "approx", "≈"; "sim", "∼"; "equiv", "≡"; "to", "→"; "rightarrow", "→"
          "leftarrow", "←"; "leftrightarrow", "↔"; "mapsto", "↦"
          "partial", "∂"; "nabla", "∇"; "ell", "ℓ"; "hbar", "ℏ"; "forall", "∀"; "exists", "∃"
          "in", "∈"; "notin", "∉"; "subset", "⊂"; "subseteq", "⊆"; "cup", "∪"; "cap", "∩"
          "emptyset", "∅"; "ldots", "…"; "cdots", "⋯"
          "lvert", "|"; "rvert", "|"; "vert", "|"; "Vert", "‖"; "|", "‖"
          "langle", "⟨"; "rangle", "⟩"; "lceil", "⌈"; "rceil", "⌉"; "lfloor", "⌊"; "rfloor", "⌋"
          "{", "{"; "}", "}"; "%", "%"; "#", "#" ] |> Map.ofList

    let private inlineFunctions = set [ "sin"; "cos"; "tan"; "log"; "ln"; "exp"; "lim"; "max"; "min"; "det"; "gcd" ]
    let private displayOnly =
        set [ "frac"; "dfrac"; "tfrac"; "cfrac"; "genfrac"; "binom"; "dbinom"; "tbinom"
              "begin"; "\\"; "left"; "middle"; "right"; "big"; "Big"; "bigg"; "Bigg"
              "bigl"; "bigr"; "Bigl"; "Bigr"; "biggl"; "biggr"; "Biggl"; "Biggr"
              "displaystyle"; "scriptstyle"; "scriptscriptstyle"; "limits"; "nolimits"
              "overset"; "underset"; "overbrace"; "underbrace"; "overline"; "underline"
              "sqrt"; "sum"; "prod"; "int"; "iint"; "iiint"; "oint"; "vdots"; "ddots" ]

    let private inlineMath (r: Reader) =
        let plain = { Text = ""; Bold = false; Italic = false; Mono = None }
        let symbol (style: MathSymbol) text = MathSymbol { style with Text = text }
        let space = symbol { plain with Mono = Some false } "\u2009"
        let fail at message = Diagnostics.fail "syntax" at r.Element message
        let display at command =
            let alternative =
                if [ "frac"; "dfrac"; "tfrac" ] |> List.contains command then " Use a/b inline or move it to an equation block."
                else " Move it to an equation block."
            fail at $"'{command}' is too tall or complex for inline math.{alternative}"
        let classify (text: string) =
            if "+−×÷±∓⋅∪∩".Contains(text, StringComparison.Ordinal) then Binary
            elif "=<>≤≥≠≈∼≡→←↔↦∈∉⊂⊆".Contains(text, StringComparison.Ordinal) then Relation
            elif "([{⟨⌈⌊".Contains(text, StringComparison.Ordinal) then Opening
            elif ")]}⟩⌉⌋".Contains(text, StringComparison.Ordinal) then Closing
            else Ordinary
        let withSpacing (nodes: (MathNode<MathSymbol> * MathClass) list) =
            let rec add previous = function
                | [] -> []
                | (node, kind) :: rest ->
                    let unary = kind = Binary && List.contains previous [ None; Some Opening; Some Binary; Some Relation ]
                    let left = previous.IsSome && previous <> Some Opening && previous <> Some Space
                    let right = match rest with (_, next) :: _ -> not (List.contains next [ Closing; Space ]) | _ -> false
                    [ if left && (kind = Binary && not unary || kind = Relation) then yield space
                      yield node
                      if right && (kind = Binary && not unary || kind = Relation || kind = Function && snd rest.Head <> Opening) then yield space
                      yield! add (Some kind) rest ]
            add None nodes
        let rec sequence style italic script depth =
            if depth > 64 then r.Fail "Math is nested too deeply."
            let nodes = ResizeArray()
            r.Skip()
            while r.Peek <> '}' do
                let nucleus, kind = atom style italic script depth
                let mutable sub = []
                let mutable sup = []
                r.Skip()
                while r.Peek = '^' || r.Peek = '_' do
                    if script then r.Fail "Inline math allows only one level of scripts. Move nested scripts to an equation block."
                    if kind = Space then r.Fail "A script requires a base."
                    let isSub = r.Take() = '_'
                    if (if isSub then not sub.IsEmpty else not sup.IsEmpty) then r.Fail "A math base cannot have two scripts of the same kind."
                    r.Skip()
                    let argument, argumentKind = atom style italic true (depth + 1)
                    if argumentKind = Space then r.Fail "A script requires a math argument."
                    if isSub then sub <- [argument] else sup <- [argument]
                    r.Skip()
                let node = if sub.IsEmpty && sup.IsEmpty then nucleus else MathScripts(nucleus, sub, sup)
                nodes.Add(node, kind)
            r.Expect '}'
            if nodes.Count = 0 || (nodes |> Seq.forall (fun (_, kind) -> kind = Space)) then
                r.Fail "Math cannot be empty."
            withSpacing (List.ofSeq nodes)
        and atom style italic script depth =
            let at = r.At
            let glyph text =
                let rune = Rune.GetRuneAt(text, 0)
                let isVariable = Rune.IsLetter rune && not ("ΓΔΘΛΞΠΣΥΦΨΩℓℏ".Contains(text, StringComparison.Ordinal))
                symbol { style with Italic = defaultArg italic isVariable } text, classify text
            let group current currentItalic =
                r.Skip()
                r.Expect '{'
                MathGroup(sequence current currentItalic script (depth + 1)), Ordinary
            match r.Peek with
            | '{' -> group style italic
            | '\\' ->
                let name = r.Command()
                match name with
                | name when displayOnly.Contains name -> display at name
                | "," | "thinspace" | ":" | ";" | " " -> space, Space
                | "mathrm" | "operatorname" -> group style (Some false)
                | "mathit" -> group style (Some true)
                | "mathbf" -> group { style with Bold = true } (Some false)
                | "mathsf" -> group { style with Mono = Some false } (Some false)
                | "mathtt" -> group { style with Mono = Some true } (Some false)
                | name when inlineFunctions.Contains name ->
                    MathGroup([ for c in name -> symbol { style with Italic = false } (string c) ]), Function
                | name ->
                    match Map.tryFind name inlineSymbols with
                    | Some text -> glyph text
                    | None -> fail at $"Unsupported inline math command '\\{name}'."
            | ('∑' | '∏' | '∫' | '∬' | '∭' | '∮' | '√' | '⋮' | '⋱') as c -> display at (string c)
            | '\'' -> r.Take() |> ignore; glyph "′"
            | '-' -> r.Take() |> ignore; glyph "−"
            | '}' | '^' | '_' | '\000' -> fail at "Expected an inline math symbol or a script argument."
            | c ->
                r.Take() |> ignore
                let text =
                    if Char.IsHighSurrogate c && Char.IsLowSurrogate r.Peek then String([| c; r.Take() |])
                    elif Char.IsSurrogate c then fail at "Invalid Unicode character in inline math."
                    else string c
                let rune = Rune.GetRuneAt(text, 0)
                if Rune.IsLetterOrDigit rune || Rune.GetUnicodeCategory rune = Globalization.UnicodeCategory.MathSymbol
                   || "+-=*/()[]<>|.,:;!?′'".Contains(c) then glyph text
                else fail at "Invalid character in inline math."
        sequence plain None false 0

    let rec private inlineBody (r: Reader) stop depth =
        if depth > 64 then r.Fail "Inline text is nested too deeply."
        let parts = ResizeArray<Inline>()
        let prose = StringBuilder()
        let flush() =
            if prose.Length > 0 then
                parts.Add(Text(prose.ToString()))
                prose.Clear() |> ignore
        while not r.End && not (stop()) do
            match r.Peek with
            | '%' -> r.Comment()
            | '\\' ->
                flush()
                let at = r.At
                match r.Command() with
                | ("textbf" | "emph" | "texttt") as name -> parts.Add(Styled(name, inlineGroup r (depth + 1)))
                | "math" ->
                    r.Skip()
                    r.Expect '{'
                    let start = r.Position
                    let nodes = inlineMath r
                    let source = r.Slice start
                    parts.Add(Inline.Math(at, source[..source.Length - 2].Trim(), nodes))
                | "\\" -> parts.Add ForcedBreak
                | " " -> parts.Add PreservedSpace
                | ("{" | "}" | "%" | "$" | "#" | "&" | "_" | "^" | "~") as literal -> parts.Add(Text literal)
                | name -> r.Fail $"Unknown inline command '\\{name}'."
            | '{' | '}' -> r.Fail "Use a supported inline command or escape literal braces."
            | c when Char.IsControl c && not (Char.IsWhiteSpace c) -> r.Fail "Unsupported control character in text."
            | _ -> prose.Append(r.Take()) |> ignore
        flush()
        List.ofSeq parts
    and private inlineGroup (r: Reader) depth =
        r.Skip()
        r.Expect '{'
        let items = inlineBody r (fun () -> r.Peek = '}') depth
        r.Expect '}'
        items

    let private resolveLinks (path: string) =
        let full = Path.GetFullPath path
        let root = Path.GetPathRoot full
        let rest = full.Substring(root.Length)
        let rec walk current remaining =
            match remaining with
            | [] -> current
            | segment :: tail ->
                let candidate = Path.Combine(current, segment)
                let linkTarget =
                    try
                        if Directory.Exists candidate then
                            let info = DirectoryInfo(candidate)
                            if isNull info.LinkTarget then None
                            else
                                let target = info.ResolveLinkTarget(true)
                                if isNull target then None else Some target.FullName
                        elif File.Exists candidate then
                            let info = FileInfo(candidate)
                            if isNull info.LinkTarget then None
                            else
                                let target = info.ResolveLinkTarget(true)
                                if isNull target then None else Some target.FullName
                        else None
                    with _ -> None
                match linkTarget with
                | Some target -> walk target tail
                | None -> walk candidate tail
        let segments =
            rest.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
        walk root (List.ofArray segments)

    let private assetPath (deckFile: string) at id (literal: string) =
        let root = Path.GetDirectoryName deckFile
        let separators = [| '/'; '\\' |]
        let driveRelative =
            literal.Length >= 2 && Char.IsAsciiLetter literal[0] && literal[1] = ':'
        if String.IsNullOrWhiteSpace literal || Path.IsPathRooted literal || driveRelative
           || literal.StartsWith('\\')
           || literal.Split(separators, StringSplitOptions.RemoveEmptyEntries) |> Array.contains ".."
           || literal |> Seq.exists Char.IsControl then
            Diagnostics.fail "asset" at id "Expected a relative image path inside the deck directory."
        let path = Path.GetFullPath(literal, root)
        let rootFull = Path.GetFullPath root
        let realRoot, realPath =
            try resolveLinks rootFull, resolveLinks path
            with error -> Diagnostics.fail "asset" at id $"Cannot resolve '{literal}': {error.Message}"
        let relative = Path.GetRelativePath(realRoot, realPath)
        let relativeSegments =
            relative.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
        if Path.IsPathRooted relative || relativeSegments |> Array.contains ".." then
            Diagnostics.fail "asset" at id "Expected a relative image path inside the deck directory."
        if not (set [ ".tikz"; ".tex"; ".pdf"; ".svg"; ".png"; ".jpg"; ".jpeg" ] |> Set.contains (Path.GetExtension(path).ToLowerInvariant())) then
            Diagnostics.fail "asset" at id "Expected a PDF, SVG, PNG, JPEG, or LaTeX figure source (.tex or .tikz)."
        try
            use _input = File.OpenRead path
            ()
        with
        | :? IOException as error -> Diagnostics.fail "asset" at id $"Cannot read '{literal}': {error.Message}"
        | :? UnauthorizedAccessException as error -> Diagnostics.fail "asset" at id $"Cannot read '{literal}': {error.Message}"
        path

    let read file =
        let fullPath = Path.GetFullPath file
        let source =
            try File.ReadAllText fullPath
            with :? IOException as error ->
                Diagnostics.fail "input" { File = fullPath; Line = 1; Column = 1 } "deck" error.Message
        let r = Reader(fullPath, source)
        let ids = HashSet<string>(StringComparer.Ordinal)
        let id (at: Location) (options: Dictionary<string, string>) =
            let candidate = value "id" "" options
            if not (idPattern.IsMatch candidate) then r.Fail "An id matching [a-z][a-z0-9-]* is required."
            r.Element <- candidate
            if not (ids.Add candidate) then Diagnostics.fail "duplicate-id" at candidate $"Duplicate ID '{candidate}'."
            candidate
        let rec block inPanel =
            let parent = r.Element
            let command = r.Preview()
            let at = r.At
            let allowed =
                match command with
                | "textbox" -> [ "variant" ]
                | "para" | "begin:bullets" | "begin:enumerate" | "begin:equation" -> []
                | "begin:panel" when not inPanel -> [ "kind"; "variant" ]
                | "begin:table" when not inPanel -> [ "cols" ]
                | "image" when not inPanel -> [ "width" ]
                | _ -> r.Fail $"Unknown or invalid block '{command}'."
            r.Require command
            let options = r.Options("id" :: allowed)
            let blockId =
                if command = "para" && not (options.ContainsKey "id") then
                    // Authored IDs cannot collide with an anonymous paragraph's source-based ID.
                    let generated = $"@para-{at.Line}-{at.Column}"
                    r.Element <- generated
                    generated
                else id at options
            let body =
                match command with
                | "para" -> TextBox(false, inlineGroup r 0)
                | "textbox" ->
                    let mono =
                        match value "variant" "" options with
                        | "" when not (options.ContainsKey "variant") -> false
                        | "mono" -> true
                        | _ -> r.Fail "The only textbox variant is 'mono'."
                    TextBox(mono, inlineGroup r 0)
                | "begin:bullets" | "begin:enumerate" ->
                    let env = command.Substring(6)
                    let items = ResizeArray<_>()
                    while r.Preview() = "item" do
                        r.Require "item"
                        items.Add(inlineBody r (fun () -> r.Starts "\\" && let next = r.Preview() in next = "item" || next.StartsWith("end:")) 0)
                    if items.Count = 0 then r.Fail "A list needs at least one item."
                    r.Require $"end:{env}"
                    BlockBody.List((env = "enumerate"), List.ofSeq items)
                | "begin:panel" ->
                    let kind =
                        match value "kind" "" options with
                        | "info" -> Info | "example" -> Example | "alert" -> Alert
                        | _ -> r.Fail "Panel kind must be info, example, or alert."
                    let variant =
                        match options.TryGetValue "variant" with
                        | false, _ -> Standard
                        | true, "code" -> Code
                        | _ -> r.Fail "The only panel variant is 'code'."
                    let title = inlineGroup r 0
                    let children = contentUntil ((=) "end:panel") true false ignore
                    r.Require "end:panel"
                    Panel(kind, variant, title, children)
                | "begin:table" ->
                    let groups = (value "cols" "" options).Split('|')
                    if groups |> Array.exists (fun group -> group.Length = 0 || Seq.exists (fun (c: char) -> not ("lcr".Contains c)) group) then
                        r.Fail "Table cols needs l/c/r alignment letters, with | allowed only between columns."
                    let columns = String.Concat groups |> Seq.map (function 'l' -> Left | 'c' -> Center | _ -> Right) |> List.ofSeq
                    let boundaries = groups |> Array.map _.Length |> Array.scan (+) 0
                    let dividers = boundaries[1 .. boundaries.Length - 2]
                    r.Skip()
                    let caption =
                        if r.Peek <> '{' then None
                        else match inlineGroup r 0 with [] -> None | text -> Some text
                    let row name =
                        r.Require name
                        let cells = [ for _ in columns -> inlineGroup r 0 ]
                        r.Skip()
                        if r.Peek = '{' then r.Fail $"A table row must have exactly {columns.Length} cells."
                        cells
                    let header = if r.Preview() = "head" then Some(row "head") else None
                    let rows = [ while r.Preview() = "row" do yield row "row" ]
                    if List.isEmpty rows then r.Fail "A table needs at least one row."
                    r.Require "end:table"
                    Table(columns, dividers, caption, header, rows)
                | "image" ->
                    let width = number r "width" 100 "100" options
                    let path = assetPath fullPath at blockId (r.Literal())
                    Figure(width, path, inlineGroup r 0)
                | _ -> Equation(displayMath r)
            r.Element <- parent
            { Id = blockId; At = at; Body = body }
        and contentUntil endsContent inPanel allowColumns footerHandler =
            let column () =
                r.Require "begin:column"
                let weight = number r "weight" Int32.MaxValue "1" (r.Options [ "weight" ])
                let content = contentUntil ((=) "end:column") false false ignore
                r.Require "end:column"
                if List.isEmpty content then r.Fail "A column needs at least one block."
                weight, content
            let item () =
                match r.Preview() with
                | "begin:columns" when allowColumns ->
                    r.Require "begin:columns"
                    let left, right = column(), column()
                    r.Require "end:columns"
                    Columns(left, right)
                | "gap" -> r.Fail "A gap must be between two blocks."
                | _ -> Block(block inPanel)
            let items = ResizeArray<_>()
            let mutable finished = false
            while not finished do
                footerHandler()
                if endsContent (r.Preview()) then finished <- true
                else
                    items.Add(item())
                    if r.Preview() = "gap" then
                        let at = r.At
                        r.Require "gap"
                        let size =
                            match r.Literal() with
                            | "small" -> Small
                            | "medium" -> Medium
                            | "large" -> Large
                            | _ -> Diagnostics.fail "syntax" at r.Element "Gap size must be small, medium, or large."
                        footerHandler()
                        if endsContent (r.Preview()) then
                            Diagnostics.fail "syntax" at r.Element "A gap must be between two blocks."
                        items.Add(Gap size)
            List.ofSeq items

        let mutable numbers = true
        let parseFooter allowNumbers (left: Inline list option ref) (right: Inline list option ref) =
            r.Require "footer"
            let allowed = if allowNumbers then [ "numbers"; "side" ] else [ "side" ]
            let options = r.Options allowed
            let side =
                match value "side" "left" options with
                | "left" -> LeftFooter
                | "right" -> RightFooter
                | _ -> r.Fail "Footer side must be 'left' or 'right'."
            if allowNumbers then
                match options.TryGetValue "numbers" with
                | false, _ -> ()
                | true, "on" -> numbers <- true
                | true, "off" -> numbers <- false
                | _ -> r.Fail "Footer numbers must be on or off."
            let parts = inlineGroup r 0
            match side with
            | LeftFooter ->
                if left.Value.IsSome then r.Fail "Repeated footer for side 'left'."
                left.Value <- Some parts
            | RightFooter ->
                if right.Value.IsSome then r.Fail "Repeated footer for side 'right'."
                right.Value <- Some parts

        r.Require "begin:deck"
        let at = { File = fullPath; Line = 1; Column = 1 }
        let metadata = Dictionary<string, Inline list>()
        let fields = Dictionary<string, Inline list>()
        let reservedFields =
            set [ "title"; "subtitle"; "author"; "footer"; "footerLeft"; "footerRight"
                  "footer-left"; "footer-right"; "slideNumber"; "content" ]
        let deckFooterLeft, deckFooterRight = ref None, ref None
        while
            match r.Preview() with
            | "title" | "subtitle" | "author" | "footer" | "field" -> true
            | _ -> false
            do
            let name = r.Preview()
            if name = "footer" then
                parseFooter true deckFooterLeft deckFooterRight
            elif name = "field" then
                r.Require "field"
                r.Skip()
                let fieldName = r.Literal()
                if not (idPattern.IsMatch fieldName) || Set.contains fieldName reservedFields then
                    r.Fail $"Field names must match [a-z][a-z0-9-]* and cannot be reserved metadata names ('{fieldName}')."
                if fields.ContainsKey fieldName then r.Fail $"Repeated field '\\field{{{fieldName}}}'."
                fields.Add(fieldName, inlineGroup r 0)
            else
                r.Require name
                if metadata.ContainsKey name then r.Fail $"Repeated metadata '\\{name}'."
                metadata.Add(name, inlineGroup r 0)
        let get key = match metadata.TryGetValue key with true, parts -> Some parts | _ -> None
        let layoutOption (options: Dictionary<string, string>) =
            match options.TryGetValue "layout" with
            | true, name when idPattern.IsMatch name -> Some name
            | true, name -> r.Fail $"Layout name '{name}' must match [a-z][a-z0-9-]*."
            | _ -> None
        let backgroundOption (options: Dictionary<string, string>) =
            match options.TryGetValue "background" with
            | false, _ -> None
            | true, "none" -> Some "none"
            | true, name when idPattern.IsMatch name -> Some name
            | true, name -> r.Fail $"Background name '{name}' must match [a-z][a-z0-9-]* or be 'none'."
        let slides =
            [ while r.Preview() <> "end:deck" do
                let command = r.Preview()
                let slideAt = r.At
                if command <> "maketitleslide" && command <> "begin:slide" && command <> "begin:customslide" then
                    r.Fail "Expected a title slide, slide, or custom slide environment."
                r.Require command
                let slideFooterLeft, slideFooterRight = ref None, ref None
                let parseSlideFooter () =
                    while r.Preview() = "footer" do
                        parseFooter false slideFooterLeft slideFooterRight
                if command = "maketitleslide" then
                    let slideOptions = r.Options [ "id"; "layout"; "background" ]
                    let layout = layoutOption slideOptions
                    let background = backgroundOption slideOptions
                    let slideId = id slideAt slideOptions
                    if layout.IsSome && background.IsSome then
                        r.Fail "Custom slides use the background defined by their layout."
                    if (get "title").IsNone then r.Fail "A title slide requires deck metadata '\\title'."
                    match layout with
                    | Some name ->
                        yield { Id = slideId; At = slideAt; Kind = Custom; Background = None; Layout = Some name
                                Title = get "title"; FooterLeft = None; FooterRight = None
                                Content = []; Clicks = [||] }
                    | None ->
                        yield { Id = slideId; At = slideAt; Kind = ManagedTitle; Background = background; Layout = None
                                Title = None; FooterLeft = None; FooterRight = None
                                Content = []; Clicks = [||] }
                elif command = "begin:customslide" then
                    let slideOptions = r.Options [ "id"; "layout" ]
                    let layout = layoutOption slideOptions
                    let slideId = id slideAt slideOptions
                    let layoutName =
                        match layout with
                        | Some name -> name
                        | None -> r.Fail "A custom slide requires a layout option, for example layout=divider."
                    r.Skip()
                    let mutable title = None
                    let mutable finished = false
                    while not finished do
                        r.Skip()
                        match r.Preview() with
                        | "footer" -> parseSlideFooter()
                        | "end:customslide" -> finished <- true
                        | _ when r.Peek = '{' && title.IsNone ->
                            title <-
                                match inlineGroup r 0 with
                                | [] -> None
                                | parts -> Some parts
                        | _ ->
                            r.Fail "Custom slides allow only a title and footer declarations, not body blocks."
                    r.Require "end:customslide"
                    yield { Id = slideId; At = slideAt; Kind = Custom; Background = None; Layout = Some layoutName
                            Title = title; FooterLeft = slideFooterLeft.Value; FooterRight = slideFooterRight.Value
                            Content = []; Clicks = [||] }
                else
                    let slideOptions = r.Options [ "id"; "background" ]
                    let background = backgroundOption slideOptions
                    let slideId = id slideAt slideOptions
                    let title = inlineGroup r 0
                    let content =
                        contentUntil (function "end:slide" | "appear" | "disappear" -> true | _ -> false) false true parseSlideFooter
                    let targets =
                        [ for item in content do
                              match item with
                              | Block b -> yield b.Id
                              | Columns((_, left), (_, right)) ->
                                  for child in left @ right do
                                      match child with Block b -> yield b.Id | _ -> ()
                              | Gap _ -> () ]
                        |> Set.ofList
                    let actions =
                        [ while r.Preview() = "appear" || r.Preview() = "disappear" do
                            let actionAt = r.At
                            let kind = if r.Command() = "appear" then Appear else Disappear
                            let step = number r "step" Int32.MaxValue "" (r.Options [ "step" ])
                            let target = r.Literal()
                            if not (ids.Contains target && targets.Contains target) then
                                Diagnostics.fail "animation-target" actionAt target $"'{target}' is not a direct block on slide '{slideId}' or in its columns."
                            yield step, { Kind = kind; Target = target; At = actionAt } ]
                    parseSlideFooter()
                    let clicks =
                        actions |> List.groupBy fst |> List.sortBy fst
                        |> List.mapi (fun index (step, group) ->
                            let actions = group |> List.map snd |> List.toArray
                            if step <> index + 1 then Diagnostics.fail "animation-step" actions[0].At actions[0].Target $"Expected animation step {index + 1}, found {step}."
                            { Step = step; Actions = actions })
                        |> List.toArray
                    let appeared, disappeared = HashSet<string>(), HashSet<string>()
                    for click in clicks do
                        for action in click.Actions do
                            let seen = if action.Kind = Appear then appeared else disappeared
                            if not (seen.Add action.Target) then Diagnostics.fail "animation-order" action.At action.Target "An action can occur only once per block."
                    let hidden = HashSet<string>()
                    for click in clicks do
                        for action in click.Actions do
                            match action.Kind with
                            | Appear when hidden.Contains action.Target -> Diagnostics.fail "animation-order" action.At action.Target "Appearance must precede disappearance."
                            | Disappear when appeared.Contains action.Target && click.Actions |> Array.exists (fun a -> a.Target = action.Target && a.Kind = Appear) ->
                                Diagnostics.fail "animation-order" action.At action.Target "Appearance and disappearance need distinct steps."
                            | Disappear -> hidden.Add action.Target |> ignore
                            | Appear -> ()
                    r.Require "end:slide"
                    yield { Id = slideId; At = slideAt; Kind = ManagedContent; Background = background; Layout = None
                            Title = Some title; FooterLeft = slideFooterLeft.Value; FooterRight = slideFooterRight.Value
                            Content = content; Clicks = clicks }
                r.Element <- "deck" ]
        if List.isEmpty slides then r.Fail "The deck needs at least one slide."
        r.Require "end:deck"
        r.Skip()
        if not r.End then r.Fail "Unexpected input after the deck."
        { At = at; Title = get "title"; Subtitle = get "subtitle"; Author = get "author"
          FooterLeft = deckFooterLeft.Value; FooterRight = deckFooterRight.Value
          Fields = fields |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq
          Numbers = numbers; Slides = slides }

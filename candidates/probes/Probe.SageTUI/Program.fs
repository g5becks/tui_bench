open System
open Benchmarks.Common.Simulation
open SageTUI

type Row =
    { Symbol: string
      Name: string
      Last: decimal option
      ChgPct: decimal option
      Volume: decimal }

type Model =
    { Rows: Row array
      Tick: int }

type Msg =
    | Tick
    | Quit

let init () =
    let rows =
        DeterministicMarketGenerator.GenerateWatchlist(5)
        |> Seq.map (fun q ->
            { Symbol = q.Symbol
              Name = q.Name
              Last = if q.LastPrice.HasValue then Some q.LastPrice.Value else None
              ChgPct = if q.ChangePercent.HasValue then Some q.ChangePercent.Value else None
              Volume = q.Volume })
        |> Seq.toArray
    { Rows = rows; Tick = 0 }, Cmd.none

let update msg model =
    match msg with
    | Tick ->
        let nextTick = model.Tick + 1
        let nextRows = Array.copy model.Rows
        let prev = nextRows.[0].Last |> Option.defaultValue 238.60m
        let delta = if nextTick % 2 = 0 then 0.05m else -0.04m
        nextRows.[0] <- { nextRows.[0] with Last = Some (prev + delta) }
        { model with Rows = nextRows; Tick = nextTick }, Cmd.none
    | Quit ->
        model, Cmd.quit

let view model =
    let headers = [ "Symbol"; "Name"; "Last"; "Chg%"; "Volume" ]
    let rows =
        model.Rows
        |> Array.map (fun q ->
            let lastStr = q.Last |> Option.map (sprintf "%.2f") |> Option.defaultValue "N/A"
            let chgStr = q.ChgPct |> Option.map (sprintf "%+.2f") |> Option.defaultValue "-"
            [ El.text q.Symbol; El.text q.Name; El.text lastStr; El.text chgStr; El.text (q.Volume.ToString("N0")) ])
        |> Array.toList

    let aapl = model.Rows.[0].Last |> Option.defaultValue 0m
    El.column [
        El.text (sprintf "SageTUI 0.9.10 (F#) Probe | Tick: %d | AAPL: %.2f | Press 'q' to quit" model.Tick aapl)
        |> El.bold
        El.table headers rows
    ] |> El.padAll 1 |> El.bordered BorderStyle.Rounded

let keySub = Keys.bind [ Key.Char (Text.Rune 'q'), Quit; Key.Char (Text.Rune 'Q'), Quit; Key.Escape, Quit ]

let subscribe _ =
    [ keySub
      Sub.intervalMs "tick" 100 (fun () -> Tick) ]

[<EntryPoint>]
let main _ =
    let program : Program<Model, Msg> =
        { Init = init
          Update = update
          View = view
          Subscribe = subscribe
          OnError = ErrorPolicy.LogAndContinue }
    App.run program
    0

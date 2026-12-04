// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application

open System
open System.Runtime.CompilerServices

/// How C# reads an F# option. An absent value crosses the boundary as an option, never as null (OB-KDR-003, addendum). Defined once, here, for every C# project.
[<Extension>]
type OptionExtensions =

    /// True when the option holds a value.
    [<Extension>]
    static member IsSome(option: 'T option) : bool = Option.isSome option

    /// True when the option holds no value.
    [<Extension>]
    static member IsNone(option: 'T option) : bool = Option.isNone option

    /// Reads the option by one function for each case.
    [<Extension>]
    static member Match<'T, 'R>(option: 'T option, some: Func<'T, 'R>, none: Func<'R>) : 'R =
        match option with
        | Some value -> some.Invoke value
        | None -> none.Invoke()

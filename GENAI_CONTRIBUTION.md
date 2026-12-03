<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Disclosing AI-assisted contributions

A contribution written with the help of a generative AI tool says so, so that a reader and a later maintainer know how the text or code came about.

## In a commit

End the commit message with these trailers.

```
Generated-by: <tool>, <date>
AI-Content: <minimal | partial | substantial>
```

`minimal` is completion of lines the author wrote. `partial` is passages generated and then revised by the author. `substantial` is a change mostly generated and then reviewed.

## In a pull request

Say which parts were AI-assisted and how they were checked.

## What does not change

The contributor signs off the commit and answers for it, whatever wrote it. Generated content is reviewed to the same standard as any other.

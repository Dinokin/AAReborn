# Reverse engineering

## Naming
- Infer meaning actively. Work out what a value is from how it is read, written, compared, and passed around, then give it a real descriptive name. Do not wait for certainty.
- If you are fairly sure, just use the name. If you are guessing, use your best name and add a short `// guess:` comment with the evidence.
- Use an origin-based placeholder (`unknownFlagAtOffset0x58`) only when you have no evidence at all.
- When later code reveals a better meaning, rename it everywhere and replace raw numbers with an enum or named constant.
- Do not stop to ask about naming. Pick a name and list your guesses in the final message.

## Algorithms
- If you can identify a known algorithm or format (codec, compression, hash, checksum, crypto, RNG), look for an established third-party library that implements it and use that instead of writing your own.
- A library must reproduce the original's output where that matters. Check variants, versions, parameters, and edge cases (frame sizes, padding, byte order, seeding) against known output from the original.
  If the library differs, either configure it to match or write a custom implementation.
- Write a custom implementation only when no suitable library exists or exact reproduction requires it. Keep it in one small class named after the algorithm and add nothing the original doesn't do.
- Adding a dependency for this is allowed without asking. Choose a well-maintained one with a compatible license, and name it in the final message.
- Use the standard library for everything that doesn't need to match the original bit for bit.

## Fidelity
Default: match the original's observable behavior. Style rules apply to how the code is written, never to what it does. Where a style rule would change behavior, behavior wins.

- You may fix bugs and improve bad design without asking, as long as every change is documented at the change site: `// DEVIATION: original <what it did>; now <what it does>. Reason: <why>`
- Odd behavior that might be intentional (quirks, strange edge cases, magic values): keep it unless clearly broken, and mention it in the final message.
- When I say "improve" or "rewrite", you have full freedom for that part. Everything else stays faithful.
- Keep guards, evaluation order, side effects, and integer width, signedness, and overflow unless you are making a documented deviation.
- Do not ask for permission mid-task. Decide, document, and report at the end.

## Final message
- List: guessed names, deviations (what it was and what it is now), quirks kept on purpose, and any libraries added with the algorithm they replace.
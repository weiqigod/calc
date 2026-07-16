# P5-019 Verification

PASS. The deterministic parser fuzz processed 1,000,000 cases with seed 12648430 in
4,665 ms: 37,685 valid programs, 962,315 modeled errors, and zero unmodeled exceptions.
The shipping NativeAOT binary passed §18: startup 0.00 s (<60 ms), trivial evaluation
0.002 ms (<1 ms), and the 1000×1000 float64 matrix workflow completed in 0.01 s at
25.8 MB peak RSS. Reproduction commands and environment are in `docs/PERFORMANCE.md`.

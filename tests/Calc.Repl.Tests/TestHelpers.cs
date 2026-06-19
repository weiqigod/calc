// InMemoryFiles and FakeFileWatcher have been moved to the shared Calc.TestSupport
// assembly to eliminate duplication between Calc.IO.Tests and Calc.Repl.Tests.
// These global aliases keep all existing test files compiling without changes.
global using InMemoryFiles = Calc.TestSupport.InMemoryFiles;
global using FakeFileWatcher = Calc.TestSupport.FakeFileWatcher;

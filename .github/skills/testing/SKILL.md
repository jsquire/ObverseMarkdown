---
name: testing
description: Applies NUnit and NSubstitute test standards for behavior, organization, assertions, and test doubles. Use when writing, modifying, debugging, or reviewing tests.
---

# Testing

- Test observable behavior and public contracts rather than implementation details.
- Document every fixture, test, and helper with an XML summary. Use single-line summaries for fields and multi-line blocks for other members.
- Use `The suite of tests for the <see cref="Type"/> class.` for fixture summaries.
- Use `Verifies functionality of the {Member} method.` (or property or constructor) for test summaries. Tests for the same member share the same summary.
- Document every parameter and document return values where applicable. Do not add a returns tag to a void-like async test.
- Separate logical setup, action, and assertion groups with blank lines. Hoist fixed test data and constants to the top of the method.
- Keep test calls on one line unless a multiline raw string argument requires otherwise.
- Name tests for the behavior and condition they verify.
- Keep each test independent and understandable without shared mutable fixture state.
- Create test subjects and mocks locally in each test rather than in fixture fields or setup methods.
- Use NUnit constraint assertions such as `Assert.That`.
- Give every assertion a descriptive message that identifies the failed check, interpolating context when helpful.
- Use `Assert.ThatAsync` for asynchronous exception assertions.
- Avoid tests whose only meaningful assertion is that ordinary valid code does not throw.
- Do not add ceremonial Arrange, Act, and Assert comments.
- Keep one fixture per production type when that mapping is natural.
- Use NSubstitute for interaction-based test doubles.
- Prefer a simple fake when it communicates behavior more clearly than a mock.
- Verify user-observable interactions rather than incidental internal calls.
- Add categories only when the repository has a concrete filtering need.
- Run the narrowest relevant test selection, then run the project or solution tests before completion.

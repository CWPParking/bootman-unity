# QA tests (independent of the feature workstreams)

- `dotnet test` here runs `Patrol/` against main's domain code, and `Pong/` too when `Runtime/Domain/Pong.cs` exists on the branch.
- `PlayMode/` is Unity-only: copy into `Assets/Bootman/Tests/PlayMode/` on the beer pong branch and run Play Mode tests.
- A test named `Validate...` that fails documents an open bug; see the XML comment on it.

# bootman-unity
Unity 6 + Firebase build of The Bootman. The full handoff package (reference web game, images, specs) stays in the
project folder; this repository holds the new code. See DEVELOPMENT_STATUS.md for exact status.
- `unity/BootmanSource/Assets/Bootman` – Unity scripts/tests (copy into `unity/Bootman3D/Assets`)
- `unity/DomainTests` – `dotnet test` (rules, no Unity needed)
- `firebase-starter/` – rules, hosting config, Functions (`cd functions && npm i && npm run test:emulators`)

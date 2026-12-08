# Firebase templates — not a completed backend
No real Firebase project/config/credentials are supplied. This is a conservative starting configuration for Claude to complete after creating the Unity project.

Use the Firebase CLI with an isolated demo emulator project, for example:
`firebase emulators:start --project demo-bootman --only auth,firestore,storage,hosting`
Run inside this folder after installing a compatible current Firebase CLI and its required Java/runtime tools. The hosting page is only a setup placeholder. Do not publish it over the current live game.

Firestore allows owners to read private player subtrees, and public reads of explicitly public config/rank documents. Client writes are denied; Claude must implement authenticated Functions/server transactions and meaningful rules tests. Storage assets are public-read/server-write; everything else is denied. There are no test-mode open rules.

Claude must create `functions/` from the supported current Firebase tooling and update firebase.json with its source/runtime after implementation. Add native SDK configs to the Unity project when real Android/iOS apps are registered; for Web supply Firebase JS configuration and the appropriate bridge. Do not assume a Unity Web export can use native Firebase binaries. A .firebaserc.example is supplied only as an emulator example; select an actual development project explicitly before deployment.

Default Hosting settings assume uncompressed development Unity Web assets. Before copying a real build, replace the placeholder index with the shell/loader, verify paths/MIME, and set compression headers only when the bytes truly use that encoding. No catch-all rewrite is configured so missing wasm/data/js stays404. Do not create a production deployment or new billing commitment merely to run local tests.

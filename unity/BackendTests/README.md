# Backend tests

- Unit tests (JSON, offline handling, error mapping): `dotnet test`
- Against local emulators (Auth + Functions + Firestore, project demo-bootman):

```
cd ../../firebase-starter
(cd functions && npm install)
firebase emulators:exec --project demo-bootman --only auth,functions,firestore "cd ../unity/BackendTests && BOOTMAN_EMULATORS=1 dotnet test"
```

# End-to-end tests

Playwright tests that start the real server (`--host standalone --port 0 --no-browser`) and drive the web client in
Chromium.

```bash
(cd ../../shared && npm ci && npm run build)
dotnet build ../../WinFormsNT.Designer.slnx -c Release
npm ci
npx playwright install --with-deps chromium   # not needed in cloud sessions: browsers are preinstalled
npx playwright test
```

`DESIGNER_SERVER_DLL` overrides the server build to test.

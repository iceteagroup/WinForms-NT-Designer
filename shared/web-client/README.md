# Web client

Runs in the IDE's webview (or a browser in standalone mode). It reads the session token from the URL fragment,
connects and completes `session/initialize`; with `?open=<path>` it opens that document, reports its viewport
(`viewport/set`, debounced while resizing) and paints the streamed frames into the frame canvas, acknowledging each
(`frame/ack`). Canvases sit on whole device pixels so frames are never resampled. The overlay canvas (glyphs) is
Phase 5 (`TODO(phase-5)` in `src/main.ts`).

The toolbox, the property grid and the Document Outline take the look of the IDE that hosts the page:
`src/hosttheme.ts` maps the colors a host sends with its `theme` message, by the host's own names, to the panels'
tokens (`--p-*` in `styles.css`), and `data-host-style` on the root keys the host's sizes and shapes. Alone in a
browser the panels keep the page's own light and dark colors.

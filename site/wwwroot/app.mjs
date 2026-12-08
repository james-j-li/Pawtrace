import { open } from "./browser/Pawtrace.Site.mjs";
const app = await open();
await app.start();

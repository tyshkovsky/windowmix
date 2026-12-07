// One in-flight write at a time. While it is outstanding, keep only the
// newest value for each control, including the last position in a drag.
export function createControlUpdates(send, reportError) {
  let pending = {}, writing = false, revision = 0;

  async function flush() {
    if (writing) return;
    writing = true;
    try {
      while (Object.keys(pending).length) {
        const patch = pending;
        pending = {};
        try { await send(patch); }
        catch (error) { reportError(error); }
      }
    } finally { writing = false; }
  }

  return {
    push(patch) {
      Object.assign(pending, patch);
      revision++;
      void flush();
    },
    get active() { return writing; },
    get revision() { return revision; }
  };
}

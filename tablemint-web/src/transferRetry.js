// Keep the exact submitted payload after an ambiguous response. Never send edited
// input with the same operation id or silently allocate a new id after a timeout.
export function createTransferRetry() {
  let body = null;
  let uncertain = false;
  return {
    get body() { return body; },
    prepare(payload) {
      if (!body) body = JSON.parse(JSON.stringify({ ...payload, operationId: crypto.randomUUID() }));
      return body;
    },
    success() { body = null; uncertain = false; },
    failure(error) {
      const terminalReceipt = error.body?.code?.startsWith('transfer_');
      const rejected = [400, 422].includes(error.status)
        || (error.status === 409 && !terminalReceipt)
        || (!uncertain && [401, 403, 404].includes(error.status));
      if (rejected) { body = null; uncertain = false; }
      else uncertain = true;
      return uncertain;
    },
  };
}

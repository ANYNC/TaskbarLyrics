const BRIDGE_VERSION = 1;

export interface BridgeOutboundMessage {
  type: string;
  key?: string;
  value?: unknown;
}

function toPayload(message: BridgeOutboundMessage): unknown {
  if (message.type === "update" || message.type === "previewUpdate") {
    return { key: message.key, value: message.value };
  }
  return Object.prototype.hasOwnProperty.call(message, "value") ? message.value : {};
}

export function postHostMessage(message: BridgeOutboundMessage): void {
  if (!message.type) return;
  window.chrome?.webview?.postMessage(
    JSON.stringify({
      version: BRIDGE_VERSION,
      type: message.type,
      payload: toPayload(message),
    })
  );
}

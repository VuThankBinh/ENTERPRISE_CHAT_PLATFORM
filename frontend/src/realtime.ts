import * as signalR from "@microsoft/signalr";
import { session } from "./api";
import { setActiveConversation } from "./notify";
import { useAuth, useChat } from "./store";

let connection: signalR.HubConnection | null = null;
let joined: string | null = null;

export function startRealtime() {
  const hub = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/chat", { accessTokenFactory: () => session.token })
    .withAutomaticReconnect()
    .build();
  connection = hub;
  hub.on("message.created", (message) => {
    useChat.getState().applyMessage(message);
    useChat.getState().announce(message);
  });
  hub.on("message.updated", (message) => useChat.getState().applyMessage(message));
  hub.on("message.unsent", (message) => useChat.getState().applyMessage(message));
  hub.on("message.hidden", (payload) => useChat.getState().hideMessage(payload.messageId, payload.conversationId));
  hub.on("message.reaction", (payload) => useChat.getState().applyReactions(payload));
  hub.on("message.read", (payload) => useChat.getState().applyRead(payload));
  hub.on("message.pinned", (payload) => useChat.getState().applyPin(payload));
  hub.on("poll.updated", (payload) => useChat.getState().applyPoll(payload));
  hub.on("conversation.updated", (payload) => useChat.getState().patchConversation(payload));
  hub.on("typing", (payload) => useChat.getState().setTyping(payload));
  hub.on("presence", (payload) => useChat.getState().setUserOnline(payload.userId, payload.online, payload.lastSeenAt));
  hub.on("presence.snapshot", (ids: string[]) => useChat.getState().setOnline(ids));
  hub.on("appearance.updated", (branding) => useChat.getState().setBranding(branding));
  hub.on("menu.updated", () => void useChat.getState().loadMenu());
  hub.onreconnected(() => {
    if (joined) void hub.invoke("JoinConversation", joined);
  });

  const unsubscribe = useChat.subscribe((state) => {
    setActiveConversation(state.activeId);
    if (hub.state !== signalR.HubConnectionState.Connected || state.activeId === joined) return;
    const previous = joined;
    joined = state.activeId;
    if (previous) void hub.invoke("LeaveConversation", previous);
    if (joined) void hub.invoke("JoinConversation", joined);
  });

  void hub.start().then(() => {
    const active = useChat.getState().activeId;
    if (active) {
      joined = active;
      void hub.invoke("JoinConversation", active);
    }
  });

  return () => {
    unsubscribe();
    joined = null;
    void hub.stop();
    connection = null;
  };
}

export function sendTyping(conversationId: string, isTyping: boolean) {
  if (connection?.state === signalR.HubConnectionState.Connected)
    void connection.invoke("Typing", conversationId, isTyping);
}

export function currentUserId() {
  return useAuth.getState().me?.user.id ?? "";
}

self.addEventListener("push", (event) => {
  let data = {};
  try {
    data = event.data ? event.data.json() : {};
  } catch {
    data = { title: "Internal Connect", body: event.data ? event.data.text() : "Bạn có tin nhắn mới" };
  }
  event.waitUntil(
    self.registration.showNotification(data.title || "Internal Connect", {
      body: data.body || "Bạn có tin nhắn mới",
      icon: "/favicon.svg",
      tag: data.conversationId || "message",
      data
    })
  );
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const conversationId = event.notification.data?.conversationId;
  const target = conversationId ? `/?c=${conversationId}` : "/";
  event.waitUntil(
    clients.matchAll({ type: "window", includeUncontrolled: true }).then((windowClients) => {
      for (const client of windowClients) {
        client.postMessage({ type: "open-conversation", conversationId });
        if ("focus" in client) return client.focus();
      }
      return clients.openWindow(target);
    })
  );
});

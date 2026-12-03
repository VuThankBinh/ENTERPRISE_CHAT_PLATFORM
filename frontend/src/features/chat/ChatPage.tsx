import { FormEvent, useEffect, useMemo, useRef, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { api, apiJson } from "../../api";
import { clock, dayLabel, emojiGroups, formatBytes, listTime, presenceText, reactions, recentEmojis, rememberEmoji } from "../../format";
import { sendTyping } from "../../realtime";
import { displayName, useAuth, useChat, useUi } from "../../store";
import type { GifItem, Member, Message, StickerPack, StoredFile, User } from "../../types";
import { Avatar, Icon, Modal, buttonClass, inputClass, quietButton } from "../../ui";

const emptyMessages: Message[] = [];
const emptyTyping: { userId: string; displayName: string; at: number }[] = [];

export function ChatPage() {
  const conversations = useChat((state) => state.conversations);
  const activeId = useChat((state) => state.activeId);
  const detail = useChat((state) => state.detail);
  const messages = useChat((state) => (activeId ? state.messages[activeId] : undefined) ?? emptyMessages);
  const typing = useChat((state) => (activeId ? state.typing[activeId] : undefined) ?? emptyTyping);
  const nicknames = useChat((state) => state.nicknames);
  const me = useAuth((state) => state.me);
  const [params, setParams] = useSearchParams();
  const [query, setQuery] = useState("");
  const [infoOpen, setInfoOpen] = useState(true);
  const [groupOpen, setGroupOpen] = useState(false);
  const [forwardMessage, setForwardMessage] = useState<Message | null>(null);
  const [readers, setReaders] = useState<Message | null>(null);
  const [lightbox, setLightbox] = useState<string | null>(null);
  const contacts = params.get("panel") === "contacts";
  const boxRef = useRef<HTMLDivElement>(null);
  const stickRef = useRef(true);

  useEffect(() => {
    const requested = params.get("c");
    if (requested && requested !== useChat.getState().activeId) void useChat.getState().open(requested);
  }, [params]);

  useEffect(() => {
    const box = boxRef.current;
    if (!box || !stickRef.current) return;
    box.scrollTop = box.scrollHeight;
  }, [messages.length, activeId]);

  const conversation = detail?.conversation.id === activeId ? detail.conversation : conversations.find((item) => item.id === activeId);
  const filtered = conversations.filter((item) => item.title.toLowerCase().includes(query.trim().toLowerCase()) || (item.lastMessagePreview ?? "").toLowerCase().includes(query.trim().toLowerCase()));

  async function onScroll() {
    const box = boxRef.current;
    if (!box) return;
    stickRef.current = box.scrollHeight - box.scrollTop - box.clientHeight < 80;
    if (box.scrollTop < 40) {
      const before = box.scrollHeight;
      await useChat.getState().loadOlder();
      requestAnimationFrame(() => {
        if (boxRef.current) boxRef.current.scrollTop = boxRef.current.scrollHeight - before;
      });
    }
  }

  return (
    <div className="relative flex h-full min-w-0">
      <aside className={`${activeId ? "hidden md:flex" : "flex"} w-full flex-col border-r border-[var(--line)] bg-[var(--panel)] md:w-[340px]`}>
        <div className="flex items-center gap-2 px-4 py-4">
          <h1 className="text-xl font-semibold">{contacts ? "Danh bạ" : "Tin nhắn"}</h1>
          <button className={`${quietButton} ml-auto`} title="Tạo nhóm" onClick={() => setGroupOpen(true)}><Icon name="UserPlus" /></button>
        </div>
        <div className="px-4 pb-3">
          <input className={inputClass} placeholder={contacts ? "Tìm nhân viên" : "Tìm cuộc trò chuyện"} value={query} onChange={(event) => setQuery(event.target.value)} />
        </div>
        <div className="scroll min-h-0 flex-1 overflow-auto">
          {contacts ? <Contacts query={query} onOpen={(id) => setParams({ c: id })} /> : filtered.map((item) => (
            <button key={item.id} onClick={() => { stickRef.current = true; setParams({ c: item.id }); }} className={`flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-[var(--hover)] ${item.id === activeId ? "bg-[var(--soft)]" : ""}`}>
              <Avatar name={item.title} url={item.avatarUrl} online={item.peerOnline} />
              <span className="min-w-0 flex-1">
                <span className="flex items-center gap-2">
                  <span className="truncate font-medium">{item.title}</span>
                  <span className="ml-auto shrink-0 text-xs text-[var(--muted)]">{listTime(item.lastMessageAt)}</span>
                </span>
                <span className="mt-0.5 flex items-center gap-2 text-sm text-[var(--muted)]">
                  <span className="truncate">{item.lastMessagePreview || "Chưa có tin nhắn"}</span>
                  {item.isMuted && <Icon name="BellOff" size={14} />}
                  {item.unreadCount > 0 && <span className="ml-auto grid h-5 min-w-5 place-items-center rounded-full bg-[var(--primary)] px-1 text-xs text-white">{item.unreadCount}</span>}
                </span>
              </span>
            </button>
          ))}
          {!contacts && filtered.length === 0 && <p className="px-4 py-8 text-center text-sm text-[var(--muted)]">Chưa có cuộc trò chuyện. Hãy tìm đồng nghiệp để bắt đầu.</p>}
        </div>
      </aside>
      {conversation && me ? (
        <section className="flex min-w-0 flex-1 flex-col" style={{ background: conversation.backgroundUrl ? `center/cover url(${conversation.backgroundUrl})` : "transparent" }}>
          <header className="flex items-center gap-3 border-b border-[var(--line)] bg-[var(--panel)] px-4 py-3">
            <button className="md:hidden" onClick={() => setParams({})}><Icon name="ArrowLeft" /></button>
            <Avatar name={conversation.title} url={conversation.avatarUrl} online={conversation.peerOnline} />
            <div className="min-w-0">
              <div className="truncate font-semibold">{conversation.title}</div>
              <div className="text-xs text-[var(--muted)]">{conversation.type === "Group" ? `${conversation.memberCount} thành viên` : presenceText(conversation.peerOnline, detail?.members.find((member) => member.userId === conversation.peerUserId)?.lastSeenAt)}</div>
            </div>
            <button className="ml-auto rounded-full p-2 hover:bg-[var(--hover)]" onClick={() => setInfoOpen((value) => !value)} title="Thông tin"><Icon name="Info" /></button>
          </header>
          <div ref={boxRef} onScroll={onScroll} className="scroll flex-1 space-y-1 overflow-auto px-4 py-4">
            {messages.map((message, index) => {
              const previous = messages[index - 1];
              const showDay = !previous || dayLabel(previous.createdAt) !== dayLabel(message.createdAt);
              return (
                <div key={message.id}>
                  {showDay && <div className="my-3 text-center text-xs text-[var(--muted)]">{dayLabel(message.createdAt)}</div>}
                  <MessageBubble
                    message={message}
                    mine={message.senderId === me.user.id}
                    members={detail?.members ?? []}
                    nicknames={nicknames}
                    sentColor={conversation.sentBubbleColor || me.settings.sentBubbleColor || "var(--primary)"}
                    receivedColor={conversation.receivedBubbleColor || me.settings.receivedBubbleColor || "var(--bubble-received)"}
                    seen={seenLabel(message, messages, detail?.members ?? [], me.user.id)}
                    onReply={() => window.dispatchEvent(new CustomEvent("ic-reply", { detail: message }))}
                    onForward={() => setForwardMessage(message)}
                    onReaders={() => setReaders(message)}
                    onImage={setLightbox}
                  />
                </div>
              );
            })}
            {typing.length > 0 && <div className="text-sm text-[var(--muted)]">{typing.map((item) => nicknames[item.userId] || item.displayName).join(", ")} đang nhập...</div>}
          </div>
          <Composer conversationId={conversation.id} members={detail?.members ?? []} isGroup={conversation.type === "Group"} />
        </section>
      ) : (
        <section className="hidden flex-1 place-items-center text-[var(--muted)] md:grid">Chọn một cuộc trò chuyện để bắt đầu.</section>
      )}
      {infoOpen && conversation && detail && <InfoPanel onClose={() => setInfoOpen(false)} />}
      {groupOpen && <GroupModal onClose={() => setGroupOpen(false)} />}
      {forwardMessage && <ForwardModal message={forwardMessage} onClose={() => setForwardMessage(null)} />}
      {readers && <ReadersModal message={readers} onClose={() => setReaders(null)} />}
      {lightbox && <div className="fixed inset-0 z-50 grid place-items-center bg-black/80 p-6" onClick={() => setLightbox(null)}><img src={lightbox} alt="" className="max-h-full max-w-full rounded-xl" /></div>}
    </div>
  );
}

function seenLabel(message: Message, messages: Message[], members: Member[], myId: string) {
  if (message.senderId !== myId || message.isUnsent) return "";
  const lastOwn = [...messages].reverse().find((item) => item.senderId === myId && !item.isUnsent);
  if (lastOwn?.id !== message.id) return "";
  const count = members.filter((member) => member.userId !== myId && member.lastReadAt && new Date(member.lastReadAt) >= new Date(message.createdAt)).length;
  if (count <= 0) return "";
  return members.length <= 2 ? "Đã xem" : `Đã xem ${count}`;
}

function MessageBubble({ message, mine, members, nicknames, sentColor, receivedColor, seen, onReply, onForward, onReaders, onImage }: {
  message: Message; mine: boolean; members: Member[]; nicknames: Record<string, string>; sentColor: string; receivedColor: string; seen: string;
  onReply: () => void; onForward: () => void; onReaders: () => void; onImage: (url: string) => void;
}) {
  const [menu, setMenu] = useState(false);
  if (message.type === "System") return <div className="py-1 text-center text-xs text-[var(--muted)]">{message.content}</div>;
  const name = nicknames[message.senderId] || message.senderGroupNickname || message.senderName;
  async function react(emoji: string) {
    const exists = message.reactions.some((item) => item.emoji === emoji && item.reactedByMe);
    await apiJson(`/api/messages/${message.id}/reactions`, exists ? "DELETE" : "POST", { emoji });
  }
  return (
    <div className={`group flex ${mine ? "justify-end" : "justify-start"} rise`} onDoubleClick={() => !message.isUnsent && void react("❤️")}>
      {!mine && <Avatar name={name} url={message.senderAvatarUrl} size={28} />}
      <div className={`relative mx-2 max-w-[min(72%,560px)] ${mine ? "items-end" : ""}`}>
        {!mine && <div className="mb-1 text-xs text-[var(--muted)]">{name}</div>}
        <div className="rounded-2xl px-3 py-2" style={{ background: mine ? sentColor : receivedColor, color: mine ? "#fff" : "var(--bubble-received-text)" }}>
          {message.isForwarded && !message.isUnsent && <div className="mb-1 text-xs opacity-80">Đã chuyển tiếp</div>}
          {message.replyTo && <div className="mb-1 rounded-xl bg-black/10 px-2 py-1 text-xs"><b>{message.replyTo.senderName}</b><div>{message.replyTo.isUnsent ? "Tin nhắn đã được thu hồi" : message.replyTo.content || message.replyTo.type}</div></div>}
          {message.isUnsent ? <i>Tin nhắn đã được thu hồi</i> : (
            <>
              {message.sticker && <img src={message.sticker.url} alt="sticker" className="h-28 w-28" />}
              {message.gifUrl && <img src={message.gifPreviewUrl || message.gifUrl} alt="GIF" className="max-h-56 rounded-xl" />}
              {message.attachments.map((file) => file.contentType.startsWith("image/") ? (
                <button key={file.id} onClick={() => onImage(file.url)}><img src={file.url} alt={file.name} className="mb-1 max-h-64 rounded-xl" /></button>
              ) : file.contentType.startsWith("video/") ? (
                <video key={file.id} src={file.url} controls className="mb-1 max-h-64 rounded-xl" />
              ) : (
                <a key={file.id} href={file.url} className="mb-1 flex items-center gap-2 underline" download={file.name}><Icon name="FileText" size={16} />{file.name} · {formatBytes(file.size)}</a>
              ))}
              {message.poll && <PollCard message={message} />}
              {message.content && <div className="whitespace-pre-wrap break-words">{renderContent(message.content, members, nicknames)}</div>}
            </>
          )}
          <div className="mt-1 text-right text-[11px] opacity-75">{message.isEdited && "đã sửa · "}{message.pending ? "đang gửi" : message.failed ? "lỗi" : clock(message.createdAt)}</div>
        </div>
        {message.reactions.length > 0 && <div className="mt-1 flex gap-1">{message.reactions.map((reaction) => <span key={reaction.emoji} className="rounded-full bg-[var(--panel)] px-2 text-xs shadow">{reaction.emoji} {reaction.count}</span>)}</div>}
        {seen && <button className="mt-1 text-xs text-[var(--muted)]" onClick={onReaders}>{seen}</button>}
        {!message.isUnsent && !message.pending && (
          <div className={`absolute top-0 ${mine ? "right-full mr-1" : "left-full ml-1"} hidden gap-1 group-hover:flex`}>
            {reactions.slice(0, 3).map((emoji) => <button key={emoji} className="rounded-full bg-[var(--panel)] px-1 shadow" onClick={() => void react(emoji)}>{emoji}</button>)}
            <button className="rounded-full bg-[var(--panel)] p-1 shadow" onClick={onReply}><Icon name="Reply" size={14} /></button>
            <button className="rounded-full bg-[var(--panel)] p-1 shadow" onClick={() => setMenu((value) => !value)}><Icon name="MoreVertical" size={14} /></button>
          </div>
        )}
        {menu && <MessageMenu message={message} mine={mine} onClose={() => setMenu(false)} onForward={onForward} onReaders={onReaders} />}
      </div>
    </div>
  );
}

function renderContent(content: string, members: Member[], nicknames: Record<string, string>) {
  return content.split(/(@\[[^\]]+\]|https?:\/\/[^\s]+)/g).map((part, index) => {
    if (part === "@[all]") return <span key={index} className="mention">@Tất cả</span>;
    const mention = part.match(/^@\[([0-9a-fA-F-]{36})\]$/);
    if (mention) {
      const member = members.find((item) => item.userId === mention[1]);
      const label = nicknames[mention[1]] || member?.privateNickname || member?.groupNickname || member?.displayName || "Thành viên";
      return <span key={index} className="mention">@{label}</span>;
    }
    if (/^https?:\/\//.test(part)) return <a key={index} href={part} target="_blank" rel="noreferrer" className="underline">{part}</a>;
    return <span key={index}>{part}</span>;
  });
}

async function copyText(value: string) {
  if (navigator.clipboard?.writeText && window.isSecureContext) {
    await navigator.clipboard.writeText(value);
    return;
  }
  const area = document.createElement("textarea");
  area.value = value;
  area.style.position = "fixed";
  area.style.left = "-9999px";
  document.body.appendChild(area);
  area.select();
  document.execCommand("copy");
  area.remove();
}

function MessageMenu({ message, mine, onClose, onForward, onReaders }: { message: Message; mine: boolean; onClose: () => void; onForward: () => void; onReaders: () => void }) {
  async function run(action: () => Promise<void>) {
    await action();
    onClose();
  }
  return (
    <div className="absolute z-20 mt-1 w-48 rounded-xl bg-[var(--panel)] p-1 text-sm shadow-[var(--shadow)]">
      <button className={`${quietButton} block w-full text-left`} onClick={() => { window.dispatchEvent(new CustomEvent("ic-reply", { detail: message })); onClose(); }}>Trả lời</button>
      <button className={`${quietButton} block w-full text-left`} onClick={onForward}>Chuyển tiếp</button>
      <button className={`${quietButton} block w-full text-left`} onClick={() => void copyText(message.content || "").then(onClose)}>Sao chép</button>
      {mine && message.type === "Text" && <button className={`${quietButton} block w-full text-left`} onClick={() => { window.dispatchEvent(new CustomEvent("ic-edit", { detail: message })); onClose(); }}>Sửa</button>}
      {mine && <button className={`${quietButton} block w-full text-left`} onClick={() => void run(() => api(`/api/messages/${message.id}/unsend`, { method: "POST" }))}>Thu hồi</button>}
      <button className={`${quietButton} block w-full text-left`} onClick={() => void run(() => api(`/api/messages/${message.id}`, { method: "DELETE" }))}>Xóa phía tôi</button>
      <button className={`${quietButton} block w-full text-left`} onClick={() => void run(() => api(`/api/messages/${message.id}/pin`, { method: message.isPinned ? "DELETE" : "POST" }))}>{message.isPinned ? "Bỏ ghim" : "Ghim"}</button>
      <button className={`${quietButton} block w-full text-left`} onClick={() => void run(() => api(`/api/messages/${message.id}/favorite`, { method: message.isFavorite ? "DELETE" : "POST" }))}>{message.isFavorite ? "Bỏ yêu thích" : "Yêu thích"}</button>
      <button className={`${quietButton} block w-full text-left`} onClick={onReaders}>Xem người đã xem</button>
    </div>
  );
}

function PollCard({ message }: { message: Message }) {
  const poll = message.poll!;
  const total = Math.max(poll.options.reduce((sum, option) => sum + option.votes, 0), 1);
  return (
    <div className="mb-1 min-w-56">
      <div className="mb-2 font-medium">{poll.question}</div>
      {poll.options.map((option) => (
        <button key={option.id} className="mb-1 block w-full overflow-hidden rounded-lg bg-black/10 text-left" onClick={() => void apiJson(`/api/polls/${poll.id}/vote`, "POST", { optionIds: poll.allowMultiple ? toggle(option.id, poll.options) : option.votedByMe ? [] : [option.id] })}>
          <span className="block px-2 py-1" style={{ background: `linear-gradient(90deg, rgba(255,255,255,.28) ${Math.round(option.votes / total * 100)}%, transparent 0)` }}>{option.text} · {option.votes}{option.votedByMe ? " ✓" : ""}</span>
        </button>
      ))}
    </div>
  );
}

function toggle(id: string, options: { id: string; votedByMe: boolean }[]) {
  const selected = options.filter((option) => option.votedByMe).map((option) => option.id);
  return selected.includes(id) ? selected.filter((item) => item !== id) : [...selected, id];
}

function Composer({ conversationId, members, isGroup }: { conversationId: string; members: Member[]; isGroup: boolean }) {
  const me = useAuth((state) => state.me)!;
  const conversation = useChat((state) => state.detail?.conversation);
  const [text, setText] = useState("");
  const [reply, setReply] = useState<Message | null>(null);
  const [editing, setEditing] = useState<Message | null>(null);
  const [panel, setPanel] = useState<"emoji" | "sticker" | "gif" | "poll" | null>(null);
  const [mention, setMention] = useState<string | null>(null);
  const [files, setFiles] = useState<StoredFile[]>([]);
  const [packs, setPacks] = useState<StickerPack[]>([]);
  const [gifs, setGifs] = useState<GifItem[]>([]);
  const [gifQuery, setGifQuery] = useState("");
  const [gifError, setGifError] = useState("");
  const [pollQuestion, setPollQuestion] = useState("");
  const [pollOptions, setPollOptions] = useState(["", ""]);
  const box = useRef<HTMLTextAreaElement>(null);
  const typingAt = useRef(0);

  useEffect(() => {
    const onReply = (event: Event) => { setEditing(null); setReply((event as CustomEvent<Message>).detail); box.current?.focus(); };
    const onEdit = (event: Event) => {
      const message = (event as CustomEvent<Message>).detail;
      setReply(null);
      setEditing(message);
      setText(tokensToText(message.content || "", members));
    };
    window.addEventListener("ic-reply", onReply);
    window.addEventListener("ic-edit", onEdit);
    return () => { window.removeEventListener("ic-reply", onReply); window.removeEventListener("ic-edit", onEdit); };
  }, [members]);

  const loadedDraft = useRef("");
  useEffect(() => {
    setReply(null); setEditing(null); setFiles([]); setText("");
    loadedDraft.current = "";
  }, [conversationId]);
  useEffect(() => {
    if (conversation?.id === conversationId && loadedDraft.current !== conversationId) {
      loadedDraft.current = conversationId;
      setText(conversation.draft || "");
    }
  }, [conversation, conversationId]);

  useEffect(() => {
    const handle = window.setTimeout(() => {
      if (!conversation || conversation.id !== conversationId) return;
      void apiJson(`/api/conversations/${conversationId}/settings`, "PUT", settingsBody(conversation, { draft: text }));
    }, 700);
    return () => window.clearTimeout(handle);
  }, [text, conversationId]);

  function onChange(value: string, cursor: number) {
    setText(value);
    const match = value.slice(0, cursor).match(/(^|\s)@([^\s@]*)$/);
    setMention(match ? match[2] : null);
    if (Date.now() - typingAt.current > 1500) {
      typingAt.current = Date.now();
      sendTyping(conversationId, true);
      window.setTimeout(() => sendTyping(conversationId, false), 2000);
    }
  }

  async function submit() {
    const parsed = textToTokens(text, members, isGroup);
    if (editing) {
      await apiJson(`/api/messages/${editing.id}`, "PUT", { content: parsed.content, mentionUserIds: parsed.mentionUserIds, mentionAll: parsed.mentionAll });
      setEditing(null); setText(""); return;
    }
    if (panel === "poll") {
      await useChat.getState().send({ type: "Poll", poll: { question: pollQuestion, options: pollOptions.filter(Boolean), allowMultiple: false } });
      setPanel(null); setPollQuestion(""); setPollOptions(["", ""]); return;
    }
    if (!parsed.content && files.length === 0) return;
    const type = files.length === 0 ? "Text" : files.every((file) => file.contentType.startsWith("image/")) ? "Image" : files.every((file) => file.contentType.startsWith("video/")) ? "Video" : "File";
    await useChat.getState().send({ type, content: parsed.content, attachmentIds: files.map((file) => file.id), replyToMessageId: reply?.id, mentionUserIds: parsed.mentionUserIds, mentionAll: parsed.mentionAll });
    setText(""); setReply(null); setFiles([]); sendTyping(conversationId, false);
  }

  async function upload(list: File[]) {
    const uploaded: StoredFile[] = [];
    for (const file of list) {
      const body = new FormData();
      body.append("file", file);
      uploaded.push(await api<StoredFile>("/api/files?purpose=attachment", { method: "POST", body }));
    }
    setFiles((current) => [...current, ...uploaded]);
  }

  const mentionItems = useMemo(() => {
    if (mention === null) return [];
    const term = mention.toLowerCase();
    const people = members.filter((member) => member.userId !== me.user.id && displayName(member).toLowerCase().includes(term));
    return people;
  }, [mention, members, me.user.id]);

  return (
    <div className="border-t border-[var(--line)] bg-[var(--panel)] p-3">
      {reply && <div className="mb-2 flex items-center gap-2 rounded-xl bg-[var(--hover)] px-3 py-2 text-sm">Trả lời {reply.senderName}<button className="ml-auto" onClick={() => setReply(null)}><Icon name="X" size={14} /></button></div>}
      {editing && <div className="mb-2 flex items-center gap-2 rounded-xl bg-[var(--hover)] px-3 py-2 text-sm">Đang sửa tin nhắn<button className="ml-auto" onClick={() => { setEditing(null); setText(""); }}><Icon name="X" size={14} /></button></div>}
      {files.length > 0 && <div className="mb-2 flex gap-2 overflow-auto">{files.map((file) => <span key={file.id} className="rounded-lg bg-[var(--hover)] px-2 py-1 text-xs">{file.name}</span>)}</div>}
      {panel === "emoji" && <EmojiPanel onPick={(emoji) => { rememberEmoji(emoji); setText((value) => value + emoji); }} />}
      {panel === "sticker" && <StickerPanel packs={packs} onOpen={async () => setPacks(await api("/api/stickers/packs"))} onPick={async (id) => { await useChat.getState().send({ type: "Sticker", stickerId: id }); setPanel(null); }} />}
      {panel === "gif" && <GifPanel query={gifQuery} setQuery={setGifQuery} items={gifs} error={gifError} onSearch={async (value) => { try { setGifError(""); setGifs(await api(`/api/gifs?q=${encodeURIComponent(value)}`)); } catch (error) { setGifError(error instanceof Error ? error.message : "Không tải được GIF"); } }} onPick={async (gif) => { await useChat.getState().send({ type: "Gif", gifUrl: gif.url, gifPreviewUrl: gif.previewUrl }); setPanel(null); }} />}
      {panel === "poll" && <div className="mb-2 rounded-xl bg-[var(--hover)] p-3"><input className={`${inputClass} mb-2`} placeholder="Câu hỏi" value={pollQuestion} onChange={(event) => setPollQuestion(event.target.value)} />{pollOptions.map((option, index) => <input key={index} className={`${inputClass} mb-2`} placeholder={`Phương án ${index + 1}`} value={option} onChange={(event) => setPollOptions(pollOptions.map((item, itemIndex) => itemIndex === index ? event.target.value : item))} />)}<button className={quietButton} onClick={() => setPollOptions([...pollOptions, ""])}>Thêm phương án</button></div>}
      {mention !== null && <div className="mb-2 max-h-40 overflow-auto rounded-xl border border-[var(--line)] bg-[var(--panel)]">{isGroup && "tất cả".includes(mention.toLowerCase()) && <button className={`${quietButton} block w-full text-left`} onClick={() => insertMention(setText, "@Tất cả ")}>@Tất cả</button>}{mentionItems.map((member) => <button key={member.userId} className={`${quietButton} block w-full text-left`} onClick={() => insertMention(setText, `@${displayName(member)} `)}>{displayName(member)}</button>)}</div>}
      <div className="flex items-end gap-2">
        <label className="rounded-full p-2 hover:bg-[var(--hover)]"><Icon name="Paperclip" /><input type="file" multiple hidden onChange={(event) => { if (event.target.files) void upload([...event.target.files]); event.target.value = ""; }} /></label>
        <button className="rounded-full p-2 hover:bg-[var(--hover)]" onClick={() => setPanel(panel === "emoji" ? null : "emoji")}><Icon name="Smile" /></button>
        <button className="rounded-full p-2 hover:bg-[var(--hover)]" onClick={() => { setPanel(panel === "sticker" ? null : "sticker"); if (packs.length === 0) void api<StickerPack[]>("/api/stickers/packs").then(setPacks); }}><Icon name="Sticker" /></button>
        <button className="rounded-full p-2 hover:bg-[var(--hover)]" onClick={() => setPanel(panel === "gif" ? null : "gif")}>GIF</button>
        {isGroup && <button className="rounded-full p-2 hover:bg-[var(--hover)]" onClick={() => setPanel(panel === "poll" ? null : "poll")} title="Bình chọn"><Icon name="BarChart3" /></button>}
        <textarea ref={box} rows={1} className={`${inputClass} max-h-32 resize-none`} placeholder="Nhập tin nhắn" value={text} onChange={(event) => onChange(event.target.value, event.target.selectionStart)} onPaste={(event) => { const pasted = [...event.clipboardData.files]; if (pasted.length) { event.preventDefault(); void upload(pasted); } }} onKeyDown={(event) => { if (event.key === "Enter" && !event.shiftKey) { event.preventDefault(); void submit(); } }} onDragOver={(event) => event.preventDefault()} onDrop={(event) => { event.preventDefault(); void upload([...event.dataTransfer.files]); }} />
        <button className="grid h-10 w-10 place-items-center rounded-full bg-[var(--primary)] text-white" onClick={() => void submit()}><Icon name="Send" size={18} /></button>
      </div>
    </div>
  );
}

function insertMention(setText: (value: string | ((value: string) => string)) => void, insertion: string) {
  setText((value) => value.replace(/(^|\s)@([^\s@]*)$/, `$1${insertion}`));
}

function tokensToText(content: string, members: Member[]) {
  return content.replaceAll("@[all]", "@Tất cả").replace(/@\[([0-9a-fA-F-]{36})\]/g, (_, id) => `@${displayName(members.find((member) => member.userId === id) || { userId: id, displayName: "Thành viên" })}`);
}

function textToTokens(text: string, members: Member[], isGroup: boolean) {
  let content = text.trim();
  const mentionAll = isGroup && content.includes("@Tất cả");
  content = content.replaceAll("@Tất cả", "@[all]");
  const ids: string[] = [];
  const sorted = [...members].sort((a, b) => displayName(b).length - displayName(a).length);
  for (const member of sorted) {
    const needle = `@${displayName(member)}`;
    if (content.includes(needle)) {
      content = content.split(needle).join(`@[${member.userId}]`);
      ids.push(member.userId);
    }
  }
  return { content, mentionUserIds: ids, mentionAll };
}

function settingsBody(conversation: NonNullable<ReturnType<typeof useChat.getState>["detail"]>["conversation"], override: { draft?: string | null; isMuted?: boolean; isPinned?: boolean; sentBubbleColor?: string | null; receivedBubbleColor?: string | null; backgroundFileId?: string | null; clearBackground?: boolean }) {
  return {
    sentBubbleColor: override.sentBubbleColor === undefined ? conversation.sentBubbleColor : override.sentBubbleColor,
    receivedBubbleColor: override.receivedBubbleColor === undefined ? conversation.receivedBubbleColor : override.receivedBubbleColor,
    backgroundFileId: override.backgroundFileId === undefined ? conversation.backgroundFileId : override.backgroundFileId,
    clearBackground: override.clearBackground ?? false,
    isMuted: override.isMuted ?? conversation.isMuted,
    draft: override.draft === undefined ? conversation.draft : override.draft,
    isPinned: override.isPinned ?? conversation.isPinned
  };
}

function EmojiPanel({ onPick }: { onPick: (emoji: string) => void }) {
  const recent = recentEmojis();
  return <div className="mb-2 max-h-52 overflow-auto rounded-xl border border-[var(--line)] p-2">{recent.length > 0 && <div className="mb-2"><div className="text-xs text-[var(--muted)]">Gần đây</div><div className="flex flex-wrap">{recent.map((emoji) => <button key={emoji} className="p-1 text-xl" onClick={() => onPick(emoji)}>{emoji}</button>)}</div></div>}{emojiGroups.filter((group) => group.items.length).map((group) => <div key={group.name} className="mb-2"><div className="text-xs text-[var(--muted)]">{group.name}</div><div className="flex flex-wrap">{group.items.map((emoji) => <button key={emoji} className="p-1 text-xl" onClick={() => onPick(emoji)}>{emoji}</button>)}</div></div>)}</div>;
}

function StickerPanel({ packs, onOpen, onPick }: { packs: StickerPack[]; onOpen: () => void; onPick: (id: string) => void }) {
  const [name, setName] = useState("");
  useEffect(() => { if (packs.length === 0) onOpen(); }, []);
  return (
    <div className="mb-2 max-h-64 overflow-auto rounded-xl border border-[var(--line)] p-2">
      <form className="mb-2 flex gap-2" onSubmit={async (event) => { event.preventDefault(); await apiJson("/api/stickers/packs", "POST", { name }); setName(""); onOpen(); }}>
        <input className={inputClass} placeholder="Bộ sticker mới" value={name} onChange={(event) => setName(event.target.value)} />
        <button className={buttonClass}>Tạo</button>
      </form>
      {packs.map((pack) => <div key={pack.id} className="mb-3"><div className="mb-1 flex items-center text-sm font-medium">{pack.name}{pack.isMine && <label className="ml-auto cursor-pointer text-[var(--primary)]">Tải lên<input hidden type="file" accept="image/*" onChange={async (event) => { const file = event.target.files?.[0]; if (!file) return; const body = new FormData(); body.append("file", file); const uploaded = await api<StoredFile>("/api/files?purpose=sticker", { method: "POST", body }); await apiJson(`/api/stickers/packs/${pack.id}`, "POST", { fileId: uploaded.id }); onOpen(); }} /></label>}</div><div className="flex flex-wrap gap-2">{pack.stickers.map((sticker) => <button key={sticker.id} onClick={() => onPick(sticker.id)}><img src={sticker.url} alt="" className="h-16 w-16 object-contain" /></button>)}</div></div>)}
    </div>
  );
}

function GifPanel({ query, setQuery, items, error, onSearch, onPick }: { query: string; setQuery: (value: string) => void; items: GifItem[]; error: string; onSearch: (value: string) => void; onPick: (gif: GifItem) => void }) {
  const searchRef = useRef(onSearch);
  searchRef.current = onSearch;
  useEffect(() => { const handle = window.setTimeout(() => searchRef.current(query), 350); return () => window.clearTimeout(handle); }, [query]);
  return <div className="mb-2 rounded-xl border border-[var(--line)] p-2"><input className={`${inputClass} mb-2`} placeholder="Tìm GIF" value={query} onChange={(event) => setQuery(event.target.value)} />{error && <p className="text-sm text-[var(--danger)]">{error}</p>}<div className="grid max-h-52 grid-cols-3 gap-2 overflow-auto">{items.map((gif) => <button key={gif.id} onClick={() => onPick(gif)}><img src={gif.previewUrl} alt={gif.description || "GIF"} className="h-24 w-full rounded-lg object-cover" /></button>)}</div></div>;
}

function Contacts({ query, onOpen }: { query: string; onOpen: (id: string) => void }) {
  const [users, setUsers] = useState<User[]>([]);
  useEffect(() => { const handle = window.setTimeout(() => void api<User[]>(`/api/users/search?q=${encodeURIComponent(query)}&limit=30`).then(setUsers), 250); return () => window.clearTimeout(handle); }, [query]);
  return <>{users.map((user) => <button key={user.id} className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-[var(--hover)]" onClick={async () => { const detail = await apiJson<{ conversation: { id: string } }>("/api/conversations/direct", "POST", { userId: user.id }); await useChat.getState().loadConversations(); onOpen(detail.conversation.id); }}><Avatar name={user.nickname || user.displayName} url={user.avatarUrl} online={user.isOnline} /><span><b>{user.nickname || user.displayName}</b><span className="block text-xs text-[var(--muted)]">{user.department || user.email}</span></span></button>)}</>;
}

function GroupModal({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState("");
  const [query, setQuery] = useState("");
  const [users, setUsers] = useState<User[]>([]);
  const [selected, setSelected] = useState<User[]>([]);
  useEffect(() => { void api<User[]>(`/api/users/search?q=${encodeURIComponent(query)}&limit=20`).then(setUsers); }, [query]);
  async function create(event: FormEvent) {
    event.preventDefault();
    const detail = await apiJson<{ conversation: { id: string } }>("/api/conversations/groups", "POST", { name, memberIds: selected.map((user) => user.id) });
    await useChat.getState().loadConversations();
    await useChat.getState().open(detail.conversation.id);
    onClose();
  }
  return <Modal title="Tạo nhóm" onClose={onClose}><form onSubmit={create}><input className={`${inputClass} mb-2`} placeholder="Tên nhóm" value={name} onChange={(event) => setName(event.target.value)} required /><input className={`${inputClass} mb-2`} placeholder="Tìm nhân viên" value={query} onChange={(event) => setQuery(event.target.value)} />{users.map((user) => <label key={user.id} className="flex items-center gap-2 py-1"><input type="checkbox" checked={selected.some((item) => item.id === user.id)} onChange={(event) => setSelected(event.target.checked ? [...selected, user] : selected.filter((item) => item.id !== user.id))} />{user.displayName}</label>)}<button className={`${buttonClass} mt-3`} disabled={selected.length === 0}>Tạo nhóm</button></form></Modal>;
}

function ForwardModal({ message, onClose }: { message: Message; onClose: () => void }) {
  const conversations = useChat((state) => state.conversations);
  const [ids, setIds] = useState<string[]>([]);
  return <Modal title="Chuyển tiếp" onClose={onClose}><div className="max-h-80 overflow-auto">{conversations.map((item) => <label key={item.id} className="flex items-center gap-2 py-1"><input type="checkbox" checked={ids.includes(item.id)} onChange={(event) => setIds(event.target.checked ? [...ids, item.id] : ids.filter((id) => id !== item.id))} />{item.title}</label>)}</div><button className={`${buttonClass} mt-3`} onClick={async () => { await apiJson(`/api/messages/${message.id}/forward`, "POST", { conversationIds: ids }); onClose(); }}>Gửi</button></Modal>;
}

function ReadersModal({ message, onClose }: { message: Message; onClose: () => void }) {
  const [rows, setRows] = useState<{ userId: string; displayName: string; avatarUrl?: string; readAt: string }[]>([]);
  useEffect(() => { void api<typeof rows>(`/api/messages/${message.id}/reads`).then(setRows); }, [message.id]);
  return <Modal title="Đã xem" onClose={onClose}>{rows.length === 0 && <p className="text-sm text-[var(--muted)]">Chưa có ai xem tin nhắn này.</p>}{rows.map((row) => <div key={row.userId} className="flex items-center gap-2 py-2"><Avatar name={row.displayName} url={row.avatarUrl} size={32} /><span>{row.displayName}<span className="block text-xs text-[var(--muted)]">{clock(row.readAt)}</span></span></div>)}</Modal>;
}

function InfoPanel({ onClose }: { onClose: () => void }) {
  const detail = useChat((state) => state.detail);
  const me = useAuth((state) => state.me);
  const [media, setMedia] = useState<StoredFile[]>([]);
  const [search, setSearch] = useState("");
  const [hits, setHits] = useState<Message[]>([]);
  const [nick, setNick] = useState("");
  const conversation = detail?.conversation;
  const peer = detail?.members.find((member) => member.userId === conversation?.peerUserId);
  useEffect(() => {
    if (!conversation) return;
    void api<{ fileId: string; name: string; contentType: string; size: number; url: string; id: string }[]>(`/api/conversations/${conversation.id}/media`).then((rows) => setMedia(rows.map((row) => ({ id: row.fileId, name: row.name, contentType: row.contentType, size: row.size, url: row.url }))));
    setNick(peer?.privateNickname || "");
  }, [conversation?.id]);
  if (!detail || !me || !conversation) return null;
  const manager = conversation.myRole === "Owner" || conversation.myRole === "Admin";
  return (
    <aside className="scroll absolute right-0 top-0 z-30 h-full w-[320px] overflow-auto border-l border-[var(--line)] bg-[var(--panel)] p-4 shadow-[var(--shadow)] lg:static lg:shadow-none">
      <div className="mb-4 flex items-center"><b>Thông tin</b><button className="ml-auto" onClick={onClose}><Icon name="X" /></button></div>
      <div className="mb-4 text-center"><Avatar name={conversation.title} url={conversation.avatarUrl} size={72} /><div className="mt-2 font-semibold">{conversation.title}</div></div>
      {conversation.type === "Direct" && peer && <form className="mb-4" onSubmit={async (event) => { event.preventDefault(); if (nick.trim()) await apiJson(`/api/nicknames/${peer.userId}`, "PUT", { nickname: nick.trim() }); else await api(`/api/nicknames/${peer.userId}`, { method: "DELETE" }); await useChat.getState().loadNicknames(); await useChat.getState().open(conversation.id); }}><div className="mb-1 text-xs text-[var(--muted)]">Biệt danh riêng, chỉ mình bạn thấy</div><input className={inputClass} value={nick} onChange={(event) => setNick(event.target.value)} placeholder={peer.displayName} /><button className={`${buttonClass} mt-2 w-full`}>Lưu biệt danh</button></form>}
      <div className="mb-4 grid grid-cols-2 gap-2 text-sm">
        <label>Màu gửi<input type="color" value={conversation.sentBubbleColor || me.settings.sentBubbleColor || "#0084FF"} onChange={(event) => void apiJson(`/api/conversations/${conversation.id}/settings`, "PUT", settingsBody(conversation, { sentBubbleColor: event.target.value })).then(() => useChat.getState().open(conversation.id))} /></label>
        <label>Màu nhận<input type="color" value={conversation.receivedBubbleColor || me.settings.receivedBubbleColor || "#F0F2F5"} onChange={(event) => void apiJson(`/api/conversations/${conversation.id}/settings`, "PUT", settingsBody(conversation, { receivedBubbleColor: event.target.value })).then(() => useChat.getState().open(conversation.id))} /></label>
      </div>
      <label className={`${quietButton} mb-2 block text-center`}>Đổi hình nền<input hidden type="file" accept="image/*" onChange={async (event) => { const file = event.target.files?.[0]; if (!file) return; const body = new FormData(); body.append("file", file); const uploaded = await api<StoredFile>("/api/files?purpose=background", { method: "POST", body }); await apiJson(`/api/conversations/${conversation.id}/settings`, "PUT", settingsBody(conversation, { backgroundFileId: uploaded.id })); await useChat.getState().open(conversation.id); }} /></label>
      <button className={`${quietButton} mb-2 w-full`} onClick={() => void api(`/api/conversations/${conversation.id}/settings/reset`, { method: "POST" }).then(() => useChat.getState().open(conversation.id))}>Khôi phục giao diện hội thoại</button>
      <button className={`${quietButton} mb-4 w-full`} onClick={() => void apiJson(`/api/conversations/${conversation.id}/settings`, "PUT", settingsBody(conversation, { isMuted: !conversation.isMuted })).then(() => useChat.getState().open(conversation.id))}>{conversation.isMuted ? "Bật thông báo hội thoại" : "Tắt tiếng hội thoại"}</button>
      <input className={`${inputClass} mb-2`} placeholder="Tìm trong hội thoại" value={search} onChange={(event) => setSearch(event.target.value)} onKeyDown={(event) => { if (event.key === "Enter") void api<Message[]>(`/api/conversations/${conversation.id}/search?q=${encodeURIComponent(search)}`).then(setHits); }} />
      {hits.map((hit) => <button key={hit.id} className="block w-full truncate py-1 text-left text-sm" onClick={() => undefined}>{hit.content}</button>)}
      <div className="mt-3 grid grid-cols-3 gap-2">{media.filter((file) => file.contentType.startsWith("image/") || file.contentType.startsWith("video/")).slice(0, 9).map((file) => file.contentType.startsWith("video/") ? <video key={file.id} src={file.url} className="h-20 w-full rounded-lg object-cover" /> : <img key={file.id} src={file.url} alt="" className="h-20 w-full rounded-lg object-cover" />)}</div>
      <h3 className="mb-2 mt-4 font-semibold">Thành viên</h3>
      {detail.members.map((member) => <MemberRow key={member.userId} member={member} manager={manager} group={conversation.type === "Group"} mine={member.userId === me.user.id} />)}
      {conversation.type === "Group" && <button className="mt-3 text-sm text-[var(--danger)]" onClick={() => void api(`/api/conversations/${conversation.id}/leave`, { method: "POST" }).then(() => useChat.getState().loadConversations())}>Rời nhóm</button>}
    </aside>
  );
}

function MemberRow({ member, manager, group, mine }: { member: Member; manager: boolean; group: boolean; mine: boolean }) {
  const conversationId = useChat((state) => state.activeId)!;
  const [nickname, setNickname] = useState(member.groupNickname || "");
  return (
    <div className="mb-2 flex items-center gap-2 text-sm">
      <Avatar name={displayName(member)} url={member.avatarUrl} online={member.isOnline} size={32} />
      <div className="min-w-0 flex-1">
        <div className="truncate">{displayName(member)} {member.role !== "Member" && <span className="text-xs text-[var(--muted)]">{member.role === "Owner" ? "Trưởng nhóm" : "Quản trị"}</span>}</div>
        {group && manager && !mine && <input className="w-full bg-transparent text-xs outline-none" value={nickname} placeholder="Biệt danh trong nhóm" onChange={(event) => setNickname(event.target.value)} onBlur={() => void apiJson(`/api/conversations/${conversationId}/members/${member.userId}/nickname`, "PUT", { nickname })} />}
      </div>
      {group && manager && !mine && member.role !== "Owner" && <button title="Xóa khỏi nhóm" onClick={() => void api(`/api/conversations/${conversationId}/members/${member.userId}`, { method: "DELETE" }).then(() => useChat.getState().open(conversationId))}><Icon name="UserMinus" size={16} /></button>}
    </div>
  );
}

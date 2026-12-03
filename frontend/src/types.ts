export interface User {
  id: string;
  email: string;
  displayName: string;
  role: string;
  avatarFileId?: string | null;
  avatarUrl?: string | null;
  phone?: string | null;
  department?: string | null;
  jobTitle?: string | null;
  bio?: string | null;
  isLocked: boolean;
  mustChangePassword: boolean;
  lastSeenAt?: string | null;
  isOnline: boolean;
  nickname?: string | null;
}

export interface UserSettings {
  theme: "light" | "dark" | string;
  primaryColor?: string | null;
  sentBubbleColor?: string | null;
  receivedBubbleColor?: string | null;
  language: string;
}

export interface NotificationSettings {
  systemEnabled: boolean;
  soundEnabled: boolean;
  soundId: string;
  volume: number;
  desktopEnabled: boolean;
  previewEnabled: boolean;
  doNotDisturb: boolean;
  doNotDisturbUntil?: string | null;
}

export interface Me {
  user: User;
  settings: UserSettings;
  notifications: NotificationSettings;
}

export interface AuthResponse {
  accessToken: string;
  accessExpiresAt: string;
  me: Me;
}

export interface Branding {
  systemName: string;
  primaryColor: string;
  secondaryColor: string;
  logoUrl?: string | null;
  faviconUrl?: string | null;
  appIconUrl?: string | null;
  loginLogoUrl?: string | null;
  notificationIcon: string;
  iconSet: string;
}

export interface MenuItem {
  id: string;
  key: string;
  label: string;
  iconName: string;
  iconSet: string;
  route: string;
  sortOrder: number;
  isVisible: boolean;
  requiresAdmin: boolean;
}

export interface Conversation {
  id: string;
  type: "Direct" | "Group" | string;
  title: string;
  avatarFileId?: string | null;
  avatarUrl?: string | null;
  lastMessagePreview?: string | null;
  lastMessageAt?: string | null;
  unreadCount: number;
  isMuted: boolean;
  isPinned: boolean;
  peerUserId?: string | null;
  peerOnline: boolean;
  draft?: string | null;
  memberCount: number;
  myRole: string;
  sentBubbleColor?: string | null;
  receivedBubbleColor?: string | null;
  backgroundFileId?: string | null;
  backgroundUrl?: string | null;
}

export interface Member {
  userId: string;
  displayName: string;
  groupNickname?: string | null;
  privateNickname?: string | null;
  avatarFileId?: string | null;
  avatarUrl?: string | null;
  role: string;
  isOnline: boolean;
  lastReadAt?: string | null;
  lastSeenAt?: string | null;
  isMuted: boolean;
}

export interface ConversationDetail {
  conversation: Conversation;
  members: Member[];
}

export interface Attachment {
  id: string;
  fileId: string;
  name: string;
  contentType: string;
  size: number;
  url: string;
}

export interface Reaction {
  emoji: string;
  count: number;
  reactedByMe: boolean;
  userIds: string[];
}

export interface Mention {
  userId?: string | null;
  isAll: boolean;
  label: string;
}

export interface Reply {
  id: string;
  senderName: string;
  type: string;
  content?: string | null;
  isUnsent: boolean;
}

export interface PollOption {
  id: string;
  text: string;
  votes: number;
  votedByMe: boolean;
}

export interface Poll {
  id: string;
  question: string;
  allowMultiple: boolean;
  options: PollOption[];
  totalVoters: number;
}

export interface Sticker {
  id: string;
  url: string;
  emoji?: string | null;
}

export interface Message {
  id: string;
  conversationId: string;
  senderId: string;
  senderName: string;
  senderAvatarFileId?: string | null;
  senderAvatarUrl?: string | null;
  senderGroupNickname?: string | null;
  type: string;
  content?: string | null;
  createdAt: string;
  isEdited: boolean;
  editedAt?: string | null;
  isUnsent: boolean;
  replyToMessageId?: string | null;
  replyTo?: Reply | null;
  isForwarded: boolean;
  clientMessageId?: string | null;
  attachments: Attachment[];
  reactions: Reaction[];
  mentions: Mention[];
  readCount: number;
  isPinned: boolean;
  isFavorite: boolean;
  sticker?: Sticker | null;
  gifUrl?: string | null;
  gifPreviewUrl?: string | null;
  poll?: Poll | null;
  pending?: boolean;
  failed?: boolean;
}

export interface StoredFile {
  id: string;
  name: string;
  contentType: string;
  size: number;
  url: string;
}

export interface StickerPack {
  id: string;
  name: string;
  isPublic: boolean;
  isMine: boolean;
  coverUrl?: string | null;
  stickers: Sticker[];
}

export interface GifItem {
  id: string;
  url: string;
  previewUrl: string;
  description?: string | null;
}

export interface AppNotification {
  id: string;
  type: string;
  title: string;
  body: string;
  conversationId?: string | null;
  messageId?: string | null;
  isRead: boolean;
  createdAt: string;
}

export interface SessionInfo {
  id: string;
  userAgent?: string | null;
  ipAddress?: string | null;
  createdAt: string;
  expiresAt: string;
  isCurrent: boolean;
  isRevoked: boolean;
}

export interface Page<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

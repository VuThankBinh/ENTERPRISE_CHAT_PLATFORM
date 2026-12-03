namespace InternalConnect.Api.Domain;

public enum UserRole
{
    User,
    Admin
}

public enum ConversationType
{
    Direct,
    Group
}

public enum MemberRole
{
    Owner,
    Admin,
    Member
}

public enum MessageType
{
    Text,
    Image,
    Video,
    File,
    Sticker,
    Gif,
    System,
    Poll
}

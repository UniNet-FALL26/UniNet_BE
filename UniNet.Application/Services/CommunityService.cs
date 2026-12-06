using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using UniNet.Application.Common;
using UniNet.Application.DTOs.Community;
using UniNet.Application.Interfaces;
using UniNet.Application.Mappings;
using UniNet.Domain.Entities;
using UniNet.Domain.Entities.Community;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public partial class CommunityService : ICommunityService
{
    private readonly UniNetDbContext _context;
    private readonly ICloudImageStorage _imageStorage;

    public CommunityService(UniNetDbContext context, ICloudImageStorage imageStorage)
    {
        _context = context;
        _imageStorage = imageStorage;
    }
    public async Task<List<PostResponse>> GetReactedPostsAsync(
        Guid currentUserId, int page, int pageSize, CancellationToken ct = default)
    {
        ValidatePagination(page, pageSize);

        // Lấy UserProfile.Id từ AccountId (điều chỉnh tên cột AccountId cho khớp entity UserProfile của bạn)
        var profileId = await _context.UserProfiles
            .Where(u => u.AccountId == currentUserId)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (profileId == Guid.Empty)
            return new List<PostResponse>();

        var query = _context.CommunityPostReactions
            .AsNoTracking()
            .Where(r => r.UserId == profileId
                        && r.Post.Status == (short)CommunityContentStatus.Published
                        && !r.Post.IsDeleted)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.PostId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new PostResponse
            {
                Id = r.Post.Id,
                AuthorUserId = r.Post.AuthorUserId,
                AuthorName = r.Post.AuthorUser.FullName ?? "",
                AuthorAvatar = r.Post.AuthorUser.AvatarUrl,
                AuthorNickname = r.Post.AuthorUser.Nickname ?? "",
                AuthorActorType = r.Post.AuthorActorType,
                Description = r.Post.Description,
                MediaUrls = r.Post.Media
                    .OrderBy(m => m.DisplayOrder)
                    .Select(m => m.FileUrl)
                    .ToList(),
                FavoriteCount = _context.CommunityPostReactions.Count(x => x.PostId == r.PostId),
                CommentCount = r.Post.Comments.Count(c => !c.IsDeleted),
                IsFavorited = true,
                IsSaved = _context.CommunityPostBookmarks.Any(b => b.PostId == r.PostId && b.UserId == profileId),
                CreatedAt = r.Post.CreatedAt,
                UpdatedAt = r.Post.UpdatedAt
            });

        return await query.ToListAsync(ct);
    }

    public async Task<List<PostResponse>> GetBookmarkedPostsAsync(
    Guid currentUserId, int page, int pageSize, CancellationToken ct = default)
    {
        ValidatePagination(page, pageSize);

        var profileId = await _context.UserProfiles
            .Where(u => u.AccountId == currentUserId)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);

        if (profileId == Guid.Empty)
            return new List<PostResponse>();

        var query = _context.CommunityPostBookmarks
            .AsNoTracking()
            .Where(b => b.UserId == profileId
                        && b.Post.Status == (short)CommunityContentStatus.Published
                        && !b.Post.IsDeleted)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.PostId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(b => new PostResponse
            {
                Id = b.Post.Id,
                AuthorUserId = b.Post.AuthorUserId,
                AuthorName = b.Post.AuthorUser.FullName ?? "",
                AuthorAvatar = b.Post.AuthorUser.AvatarUrl,
                AuthorNickname = b.Post.AuthorUser.Nickname ?? "",
                AuthorActorType = b.Post.AuthorActorType,
                Description = b.Post.Description,
                MediaUrls = b.Post.Media
                    .OrderBy(m => m.DisplayOrder)
                    .Select(m => m.FileUrl)
                    .ToList(),
                FavoriteCount = _context.CommunityPostReactions.Count(x => x.PostId == b.PostId),
                CommentCount = b.Post.Comments.Count(c => !c.IsDeleted),
                IsFavorited = _context.CommunityPostReactions.Any(r => r.PostId == b.PostId && r.UserId == profileId),
                IsSaved = true,
                CreatedAt = b.Post.CreatedAt,
                UpdatedAt = b.Post.UpdatedAt
            });

        return await query.ToListAsync(ct);
    }

    private static void ValidatePagination(int page, int pageSize)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 50)
            throw new CommunityException("INVALID_PAGE", "Invalid pagination parameters.");
    }
    public async Task<List<PostResponse>> GetFeedAsync(
        Guid currentUserId,
        int page,
        int pageSize,
        Guid? authorUserId = null,
        string? seed = null)
    {
        // 1. Ánh xạ từ AccountId (currentUserId) sang UserProfile.Id (actualUserId)
        Guid actualUserId = Guid.Empty;
        if (currentUserId != Guid.Empty)
        {
            var userProfile = await _context.UserProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.AccountId == currentUserId);

            if (userProfile != null)
            {
                actualUserId = userProfile.Id;
            }
        }

        var baseQuery = _context.CommunityPosts
            .Where(p => !p.IsDeleted && p.Status == (short)CommunityContentStatus.Published &&
                (authorUserId == null || p.AuthorUserId == authorUserId));

        // 2. Xáo trộn ngẫu nhiên theo seed khi xem bảng tin chung (không lọc theo tác giả)
        if (authorUserId == null && !string.IsNullOrWhiteSpace(seed))
        {
            var allIds = await baseQuery
                .Select(p => p.Id)
                .ToListAsync();

            var pageIds = allIds
                .OrderBy(id => ComputeDeterministicHash(seed, id))
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            if (pageIds.Count == 0)
                return new List<PostResponse>();

            var pageQuery = _context.CommunityPosts
                .Include(p => p.AuthorUser)
                .Include(p => p.Media)
                .Where(p => pageIds.Contains(p.Id));

            var items = await PostResponses(pageQuery, actualUserId).ToListAsync();

            // Giữ đúng thứ tự đã xáo trộn vì câu lệnh SQL `WHERE Id IN (...)` không bảo toàn thứ tự
            var orderMap = pageIds
                .Select((id, index) => new { id, index })
                .ToDictionary(x => x.id, x => x.index);

            return items
                .OrderBy(x => orderMap.GetValueOrDefault(x.Id, int.MaxValue))
                .ToList();
        }

        // 3. Fallback: Sắp xếp mới nhất trước nếu xem trang cá nhân hoặc không truyền seed
        var postsQuery = baseQuery
            .Include(p => p.AuthorUser)
            .Include(p => p.Media)
            .OrderByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize);

        return await PostResponses(postsQuery, actualUserId).ToListAsync();
    }

    // Dùng FNV-1a hash thay cho string.GetHashCode() vì GetHashCode() thay đổi mỗi lần restart server
    private static uint ComputeDeterministicHash(string seed, Guid postId)
    {
        const uint fnvPrime = 16777619;
        uint hash = 2166136261;

        foreach (char c in seed)
        {
            hash ^= c;
            hash *= fnvPrime;
        }

        foreach (byte b in postId.ToByteArray())
        {
            hash ^= b;
            hash *= fnvPrime;
        }

        return hash;
    }

    public async Task<List<PostResponse>> GetOwnPostsAsync(Guid currentUserId, int page, int pageSize, CancellationToken ct = default)
    {
        if (page < 1 || page > 1000000 || pageSize < 1 || pageSize > 50)
            throw new CommunityException("INVALID_PAGE", "Thông tin phân trang không hợp lệ.");
        var profileId = await _context.UserProfiles.AsNoTracking()
            .Where(p => p.AccountId == currentUserId && p.Account.Status == UniNet.Domain.AccountStatus.Active)
            .Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct)
            ?? throw new CommunityException("FORBIDDEN", "Tài khoản không có quyền xem bài đăng này.", 403);
        var query = _context.CommunityPosts.AsNoTracking()
            .Where(p => p.AuthorUserId == profileId && !p.IsDeleted && p.Status == (short)CommunityContentStatus.Published)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize);
        return await PostResponses(query, profileId).ToListAsync(ct);
    }

    private IQueryable<PostResponse> PostResponses(IQueryable<CommunityPost> postsQuery, Guid actualUserId) => postsQuery.Select(p => new PostResponse
        {
            Id = p.Id,
            AuthorUserId = p.AuthorUserId,
            AuthorName = p.AuthorUser.FullName ?? "Ẩn danh",
            AuthorAvatar = p.AuthorUser.AvatarUrl,
            AuthorNickname = p.AuthorUser.Nickname ?? "Ẩn danh",
            AuthorActorType = p.AuthorActorType,
            Description = p.Description,
            MediaUrls = p.Media.OrderBy(m => m.DisplayOrder).Select(m => m.FileUrl).ToList(),
            FavoriteCount = p.FavoriteCount,
            CommentCount = p.CommentCount,
            // 2. Sử dụng actualUserId (UserProfile.Id) để kiểm tra trạng thái Favorited & Saved
            IsFavorited = actualUserId != Guid.Empty && _context.CommunityPostReactions.Any(r => r.PostId == p.Id && r.UserId == actualUserId),
            IsSaved = actualUserId != Guid.Empty && _context.CommunityPostBookmarks.Any(b => b.PostId == p.Id && b.UserId == actualUserId),
            CreatedAt = p.CreatedAt,
            UpdatedAt = p.UpdatedAt
        });

    public async Task<Guid> CreatePostAsync(Guid currentUserId, CreatePostRequest request, CancellationToken ct = default)
    {
        var userProfile = await _context.UserProfiles
            .FirstOrDefaultAsync(u => u.AccountId == currentUserId, ct);

        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "Không tìm thấy hồ sơ người dùng.", 404);

        bool hasDescription = !string.IsNullOrWhiteSpace(request.Description);
        bool hasFiles = request.Files != null && request.Files.Count > 0;

        if (!hasDescription && !hasFiles)
            throw new CommunityException("INVALID_POST", "Bài viết phải có mô tả hoặc ít nhất 1 hình ảnh.", 400);

        // 1. Tạo entity post từ extension ToEntity()
        var post = request.ToEntity(userProfile.Id, (short)CommunityActorType.Student);

        // 2. Upload file lên Cloudinary và gắn vào post.Media
        if (hasFiles)
        {
            int displayOrder = 0;
            foreach (var file in request.Files!)
            {
                if (file.Length == 0) continue;

                var extension = Path.GetExtension(file.FileName).ToLowerInvariant().TrimStart('.');
                if (extension is not ("png" or "jpg" or "jpeg" or "webp"))
                {
                    throw new CommunityException("INVALID_IMAGE_FORMAT", $"Định dạng ảnh .{extension} không hợp lệ.", 400);
                }

                using var memoryStream = new MemoryStream();
                await file.CopyToAsync(memoryStream, ct);

                var publicId = $"community/posts/{post.Id}/{Guid.NewGuid():N}";
                var format = extension == "jpeg" ? "jpg" : extension;

                var uploadResult = await _imageStorage.Upload(
                    new ImageUploadRequest(memoryStream.ToArray(), publicId, format, "image"),
                    ct
                );

                post.Media.Add(new CommunityPostMedia
                {
                    Id = Guid.NewGuid(),
                    PostId = post.Id,
                    MediaType = (short)MediaType.Image,
                    FileUrl = uploadResult.ImageUrl,
                    DisplayOrder = displayOrder++,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        _context.CommunityPosts.Add(post);
        await _context.SaveChangesAsync(ct);

        return post.Id;
    }

    public async Task<string> ToggleReactionAsync(Guid postId, Guid currentUserId)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var actualUserId = userProfile.Id;

        var post = await _context.CommunityPosts.FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);
        if (post == null)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        var existingReaction = await _context.CommunityPostReactions
            .FirstOrDefaultAsync(r => r.PostId == postId && r.UserId == actualUserId);

        string actionResult;
        if (existingReaction != null)
        {
            _context.CommunityPostReactions.Remove(existingReaction);
            post.FavoriteCount = Math.Max(0, post.FavoriteCount - 1);
            actionResult = "Unliked";
        }
        else
        {
            _context.CommunityPostReactions.Add(new CommunityPostReaction
            {
                PostId = postId,
                UserId = actualUserId,
                CreatedAt = DateTimeOffset.UtcNow
            });
            post.FavoriteCount += 1;
            actionResult = "Liked";
        }

        await _context.SaveChangesAsync();
        return actionResult;
    }

    public async Task<string> ToggleBookmarkAsync(Guid postId, Guid currentUserId)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var actualUserId = userProfile.Id;

        bool postExists = await _context.CommunityPosts.AnyAsync(p => p.Id == postId && !p.IsDeleted);
        if (!postExists)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        var existingBookmark = await _context.CommunityPostBookmarks
            .FirstOrDefaultAsync(b => b.PostId == postId && b.UserId == actualUserId);

        string actionResult;
        if (existingBookmark != null)
        {
            _context.CommunityPostBookmarks.Remove(existingBookmark);
            actionResult = "Unsaved";
        }
        else
        {
            _context.CommunityPostBookmarks.Add(new CommunityPostBookmark
            {
                PostId = postId,
                UserId = actualUserId,
                CreatedAt = DateTimeOffset.UtcNow
            });
            actionResult = "Saved";
        }

        await _context.SaveChangesAsync();
        return actionResult;
    }

    // 1. LẤY DANH SÁCH BÌNH LUẬN (Bổ sung AuthorAvatarUrl)
    public async Task<List<CommentResponse>> GetCommentsAsync(Guid postId)
    {
        var allComments = await _context.CommunityPostComments
            .Include(c => c.AuthorUser)
            .Include(c => c.ReplyToUser)
            .Where(c => c.PostId == postId && !c.IsDeleted)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync();

        var rootComments = allComments.Where(c => c.ParentCommentId == null).ToList();

        var response = rootComments.Select(root => new CommentResponse
        {
            Id = root.Id,
            PostId = root.PostId,
            AuthorUserId = root.AuthorUserId,
            AuthorName = root.AuthorUser?.FullName ?? "Ẩn danh",
            AuthorAvatarUrl = root.AuthorUser?.AvatarUrl,
            AuthorNickname = root.AuthorUser?.Nickname ?? "Ẩn danh",
            ParentCommentId = root.ParentCommentId,
            Content = root.Content,
            CreatedAt = root.CreatedAt,
            Replies = allComments
                .Where(reply => reply.ParentCommentId == root.Id)
                .Select(reply => new CommentResponse
                {
                    Id = reply.Id,
                    PostId = reply.PostId,
                    AuthorUserId = reply.AuthorUserId,
                    AuthorName = reply.AuthorUser?.FullName ?? "Ẩn danh",
                    AuthorAvatarUrl = reply.AuthorUser?.AvatarUrl,
                    AuthorNickname = reply.AuthorUser?.Nickname ?? "Ẩn danh",
                    ParentCommentId = reply.ParentCommentId,
                    ReplyToUserId = reply.ReplyToUserId,
                    ReplyToUserName = reply.ReplyToUser?.FullName,
                    ReplyToNickname = reply.ReplyToUser?.Nickname,
                    Content = reply.Content,
                    CreatedAt = reply.CreatedAt
                }).ToList()
        }).ToList();

        return response;
    }

    // 2. TẠO BÌNH LUẬN GỐC
    public async Task<CommentResponse> CreateCommentAsync(Guid postId, Guid currentUserId, CreateCommentRequest request)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var post = await _context.CommunityPosts.FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);
        if (post == null)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        var now = DateTimeOffset.UtcNow;
        var newComment = request.ToEntity(postId, userProfile.Id);
        newComment.CreatedAt = now;

        _context.CommunityPostComments.Add(newComment);
        post.CommentCount += 1;

        await _context.SaveChangesAsync();

        return new CommentResponse
        {
            Id = newComment.Id,
            PostId = postId,
            AuthorUserId = userProfile.Id,
            AuthorName = userProfile.FullName ?? "Ẩn danh",
            AuthorAvatarUrl = userProfile.AvatarUrl,
            ParentCommentId = null,
            Content = newComment.Content,
            CreatedAt = newComment.CreatedAt,
            Replies = new List<CommentResponse>()
        };
    }

    public async Task<CommentResponse> CreateReplyAsync(Guid targetCommentId, Guid currentUserId, CreateReplyRequest request)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        // 1. Tìm comment mà người dùng bấm "Trả lời"
        var targetComment = await _context.CommunityPostComments
            .Include(c => c.AuthorUser)
            .FirstOrDefaultAsync(c => c.Id == targetCommentId && !c.IsDeleted);

        if (targetComment == null)
            throw new CommunityException("COMMENT_NOT_FOUND", "Target comment not found.", 404);

        var post = await _context.CommunityPosts.FirstOrDefaultAsync(p => p.Id == targetComment.PostId && !p.IsDeleted);
        if (post == null)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        // 2. KỸ THUẬT PHẲNG HÓA (FLATTENING): 
        // Nếu targetComment đã là một Reply (đã có ParentCommentId), thì ParentCommentId của Reply mới sẽ lấy theo ParentCommentId của nó (quy về Root).
        // Nếu targetComment là Root Comment, thì lấy trực tiếp Id của targetComment.
        Guid rootParentId = targetComment.ParentCommentId ?? targetComment.Id;

        // 3. Xác định người được phản hồi (ReplyToUser)
        Guid replyToUserId = targetComment.AuthorUserId;
        string? replyToUserName = targetComment.AuthorUser?.FullName;

        var now = DateTimeOffset.UtcNow;
        var newReply = new CommunityPostComment
        {
            Id = Guid.NewGuid(),
            PostId = targetComment.PostId,
            ParentCommentId = rootParentId, // <-- Đã quy về Root Comment
            AuthorUserId = userProfile.Id,
            ReplyToUserId = replyToUserId,
            Content = request.Content,
            IsDeleted = false,
            CreatedAt = now
        };

        _context.CommunityPostComments.Add(newReply);
        post.CommentCount += 1;

        await _context.SaveChangesAsync();

        return new CommentResponse
        {
            Id = newReply.Id,
            PostId = newReply.PostId,
            ParentCommentId = rootParentId,
            AuthorUserId = userProfile.Id,
            AuthorName = userProfile.FullName ?? "Ẩn danh",
            AuthorAvatarUrl = userProfile.AvatarUrl,
            ReplyToUserId = replyToUserId,
            ReplyToUserName = replyToUserName,
            Content = newReply.Content,
            CreatedAt = newReply.CreatedAt,
            Replies = new List<CommentResponse>()
        };
    }
    public async Task ReportPostAsync(Guid postId, Guid currentUserId, CreateReportRequest request)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var actualUserId = userProfile.Id;

        bool postExists = await _context.CommunityPosts.AnyAsync(p => p.Id == postId && !p.IsDeleted);
        if (!postExists)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        var report = new ContentReport
        {
            Id = Guid.NewGuid(),
            PostId = postId,
            ReporterUserId = actualUserId,
            Reason = request.Reason,
            Status = (short)ReportStatus.Open,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _context.ContentReports.Add(report);
        await NotificationService.EnqueuePermissionAsync(_context, NotificationPermissionPolicy.CommunityReview,
            new("community.report.submitted", "Community", "Bài viết cần được xem xét",
                "Có một bài viết bị báo cáo cần được xem xét.", "ContentReport", report.Id,
                EventKey: $"content-report:{report.Id}:submitted", Audience: "Permission",
                RequiredPermission: NotificationPermissionPolicy.CommunityReview, SenderUserId: currentUserId));
        await _context.SaveChangesAsync();
    }

    public async Task UpdatePostAsync(Guid postId, Guid currentUserId, UpdatePostRequest request, CancellationToken ct = default)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId, ct);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var post = await _context.CommunityPosts
            .Include(p => p.Media)
            .FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted, ct);

        if (post == null)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        if (post.AuthorUserId != userProfile.Id)
            throw new CommunityException("FORBIDDEN_ACTION", "You do not have permission to update this post.", 403);

        var keepUrls = request.KeepMediaUrls ?? new List<string>();
        var newFiles = request.NewFiles ?? new List<IFormFile>();

        // Validate: Bài viết sau khi cập nhật không được rỗng cả text lẫn media
        bool willHaveDescription = !string.IsNullOrWhiteSpace(request.Description);
        bool willHaveMedia = keepUrls.Count > 0 || newFiles.Count > 0;

        if (!willHaveDescription && !willHaveMedia)
            throw new CommunityException("INVALID_POST", "Bài viết phải có mô tả hoặc ít nhất 1 hình ảnh/video.", 400);

        // 1. Cập nhật thông tin chữ
        post.Description = request.Description?.Trim();
        post.UpdatedAt = DateTimeOffset.UtcNow;

        // 2. Lọc danh sách media bị xóa (những media đang có trong DB nhưng KHÔNG nằm trong KeepMediaUrls)
        var mediaToRemove = post.Media.Where(m => !keepUrls.Contains(m.FileUrl)).ToList();

        foreach (var media in mediaToRemove)
        {
            // Trích xuất publicId từ Cloudinary URL để xóa file trên Cloudinary (nếu cần)
            // Ví dụ URL: https://res.cloudinary.com/cloud/image/upload/v12345/community/posts/postId/mediaId.jpg
            var publicId = ExtractPublicIdFromUrl(media.FileUrl);
            if (!string.IsNullOrEmpty(publicId))
            {
                try
                {
                    await _imageStorage.Destroy(publicId, ct);
                }
                catch
                {
                    // Log cảnh báo nếu cần, không chặn tiến trình update DB
                }
            }

            _context.CommunityPostMedia.Remove(media);
        }

        // 3. Xử lý Upload các file MỚI gửi lên
        if (newFiles.Count > 0)
        {
            int currentMaxOrder = post.Media.Except(mediaToRemove).Select(m => m.DisplayOrder).DefaultIfEmpty(-1).Max();

            foreach (var file in newFiles)
            {
                if (file.Length == 0) continue;

                var extension = Path.GetExtension(file.FileName).ToLowerInvariant().TrimStart('.');
                if (extension is not ("png" or "jpg" or "jpeg" or "webp" or "mp4" or "webm" or "mov"))
                {
                    throw new CommunityException("INVALID_FILE_FORMAT", $"Định dạng .{extension} không được hỗ trợ.", 400);
                }

                var isVideo = extension is "mp4" or "webm" or "mov";
                var resourceType = isVideo ? "video" : "image";
                var format = (extension == "jpeg") ? "jpg" : extension;

                using var memoryStream = new MemoryStream();
                await file.CopyToAsync(memoryStream, ct);

                var publicId = $"community/posts/{post.Id}/{Guid.NewGuid():N}";
                var uploadResult = await _imageStorage.Upload(
                    new ImageUploadRequest(memoryStream.ToArray(), publicId, format, resourceType),
                    ct
                );

                _context.CommunityPostMedia.Add(new CommunityPostMedia
                {
                    Id = Guid.NewGuid(),
                    PostId = post.Id,
                    MediaType = (short)(isVideo ? 1 : 0),
                    FileUrl = uploadResult.ImageUrl,
                    DisplayOrder = ++currentMaxOrder,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await _context.SaveChangesAsync(ct);
    }

    // Hàm phụ trợ tách PublicId từ Cloudinary URL
    private static string? ExtractPublicIdFromUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            var path = uri.AbsolutePath; // /cloudName/image/upload/v123456/folder/file.jpg
            var parts = path.Split(new[] { "/upload/" }, StringSplitOptions.None);
            if (parts.Length < 2) return null;

            var relativePath = parts[1]; // v123456/folder/file.jpg
            var firstSlashIndex = relativePath.IndexOf('/');
            if (firstSlashIndex >= 0)
            {
                relativePath = relativePath[(firstSlashIndex + 1)..]; // folder/file.jpg
            }

            var lastDotIndex = relativePath.LastIndexOf('.');
            if (lastDotIndex > 0)
            {
                relativePath = relativePath[..lastDotIndex]; // folder/file
            }

            return relativePath;
        }
        catch
        {
            return null;
        }
    }
    public async Task DeletePostAsync(Guid postId, Guid currentUserId)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var post = await _context.CommunityPosts.FirstOrDefaultAsync(p => p.Id == postId && !p.IsDeleted);
        if (post == null)
            throw new CommunityException("POST_NOT_FOUND", "Post not found.", 404);

        if (post.AuthorUserId != userProfile.Id)
            throw new CommunityException("FORBIDDEN_ACTION", "You do not have permission to delete this post.", 403);

        post.IsDeleted = true;
        post.UpdatedAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync();
    }

    public async Task UpdateCommentAsync(Guid commentId, Guid currentUserId, UpdateCommentRequest request)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var comment = await _context.CommunityPostComments.FirstOrDefaultAsync(c => c.Id == commentId && !c.IsDeleted);
        if (comment == null)
            throw new CommunityException("COMMENT_NOT_FOUND", "Comment not found.", 404);

        if (comment.AuthorUserId != userProfile.Id)
            throw new CommunityException("FORBIDDEN_ACTION", "You do not have permission to update this comment.", 403);

        comment.Content = request.Content;

        await _context.SaveChangesAsync();
    }

    public async Task DeleteCommentAsync(Guid commentId, Guid currentUserId)
    {
        var userProfile = await _context.UserProfiles.FirstOrDefaultAsync(u => u.AccountId == currentUserId);
        if (userProfile == null)
            throw new CommunityException("USER_NOT_FOUND", "User profile not found.", 404);

        var comment = await _context.CommunityPostComments.FirstOrDefaultAsync(c => c.Id == commentId && !c.IsDeleted);
        if (comment == null)
            throw new CommunityException("COMMENT_NOT_FOUND", "Comment not found.", 404);

        if (comment.AuthorUserId != userProfile.Id)
            throw new CommunityException("FORBIDDEN_ACTION", "You do not have permission to delete this comment.", 403);

        comment.IsDeleted = true;

        var post = await _context.CommunityPosts.FirstOrDefaultAsync(p => p.Id == comment.PostId);
        if (post != null)
        {
            post.CommentCount = Math.Max(0, post.CommentCount - 1);
        }

        await _context.SaveChangesAsync();
    }
}

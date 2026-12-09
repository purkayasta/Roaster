ALTER TABLE "CommentThreads"
    ADD COLUMN IF NOT EXISTS "FileName" text NOT NULL DEFAULT '';

-- Existing threads were matched by line only, so give each the first comment on that line.
UPDATE "CommentThreads" t
SET "FileName" = COALESCE((
    SELECT c.value ->> 'FileName'
    FROM "Reviews" r, jsonb_array_elements(r."Comments") WITH ORDINALITY AS c(value, position)
    WHERE r."Id" = t."ReviewId" AND (c.value ->> 'LineNumber')::int = t."LineNumber"
    ORDER BY c.position
    LIMIT 1
), '')
WHERE t."FileName" = '';

ALTER TABLE "CommentThreads"
    DROP CONSTRAINT IF EXISTS "CommentThreads_ReviewId_LineNumber_key",
    DROP CONSTRAINT IF EXISTS "CommentThreads_ReviewId_FileName_LineNumber_key",
    ADD CONSTRAINT "CommentThreads_ReviewId_FileName_LineNumber_key" UNIQUE ("ReviewId", "FileName", "LineNumber");

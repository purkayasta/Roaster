-- Jobs that were never queued or finished would block new submissions for their session.
UPDATE "Submissions"
SET "Status" = 40, "UpdatedAt" = now()
WHERE "Status" IN (10, 20) AND "UpdatedAt" < now() - interval '1 hour';

# Class codes and results by class

Students enter a **class code** when they start an assessment. The code links the attempt to one of the teacher's classes, permanently. One assessment link serves all of a teacher's classes.

## Teachers: `/Teacher/Classes`

- **Create** a class with a name (unique per teacher) and an optional level. Each class gets a random code.
- **Copy** the code (shown as `XXXX-XXXX`).
- **New code** replaces the code. The old code stops working immediately, and earlier submissions stay in the class.
- **Deactivate** stops the code from starting new attempts. Students who already started can still resume and submit. **Reactivate** turns the code back on.
- **Edit details** renames the class or changes its level.
- **Submissions** (`/Teacher/Classes/{id}`) lists the class's submissions across all the teacher's assessments, with statistics per assessment and a CSV export.
- The workspace warns when the teacher has no active class, because students can't start without a code.
- **Weekly lessons** put the class into the admin teaching timetable (see below).

Every action is checked on the server against the signed-in teacher. Another teacher's class answers **404**.

## Weekly lessons and the teaching timetable

A class can have weekly lessons (day, start, end, first lesson date). Each one is a normal weekly class in **Teaching schedule**, for the class's teacher, labelled with the class name and linked to the class (`TeachingSchedules.StudentClassId`). Its lessons are generated into **Daily attendance** and **Attendance reports** like any other weekly class, so admins don't enter them again.

- **Where teachers add them:** in the optional *Weekly lesson* fields when creating a class, or with **Add weekly lesson** on a class card.
- **Checks:** the same as for admins. The end must be after the start, and the lesson must not overlap the teacher's other weekly or one-off classes. Teachers can only start lessons today or later, so they can't create back-dated attendance obligations.
- **Removing:** a teacher can remove a weekly lesson only before its first lesson date. After that it is part of attendance records, and only an admin can change or end it (as for any weekly class: past lessons and recorded outcomes are kept).
- **Renaming** a class relabels its running weekly lessons and their lessons still to come. Past lessons keep the name they had.
- **Admins:** the timetable marks these slots **Added by teacher** (or **Linked class** when an admin linked them). The weekly-class form has a **Teacher's class** picker to link any slot to one of that teacher's classes. A class of another teacher is refused. Left empty, the label defaults to the class name.
- **Deactivating** a class's code does not end its lessons; the class may still be taught. An admin ends them in the timetable when the class stops.
- **Activity log:** `class.timetable-added` and `class.timetable-removed` record each teacher change.

## Students: the start form

The **Class code** field is required. It accepts lower case, spaces and a dash. The server checks, in order:

| Check | Message shown |
|---|---|
| No code entered | Enter your class code. |
| Code unknown, malformed, or belonging to **another teacher** | We couldn't find that class code for this assessment… (one message, so the form never reveals that a code exists elsewhere) |
| Class deactivated | This class code is no longer active… |
| Class has a level that differs from the assessment's level | This class code can't be used for this assessment… |

The class is found from the code alone. A class id sent by the browser is ignored. Failed starts create nothing.

**Resuming** an unfinished attempt (on another device, with the resume code) needs the current code of the class the attempt started in. This works even if that class was deactivated since, so nobody is locked out mid-assessment. Attempts started before this release take the class of the first valid code entered on resume.

## Results by class

On the teacher results page (`/Teacher/Results/{id}`) and the admin results page (`/Admin/Tests/Results?id=`):

- A **Class** filter (All classes, each class, "Unassigned (before class codes)"), carried in `?class=`. It applies to the stats cards, the score distribution, the lists and the CSV.
- A **Class** column in the submission and in-progress lists.
- A **By class** table: submissions, average, median, highest and lowest per class. Each row links to the filtered view.
- **Download CSV**: the current filter, with student, email, class, score, max score, percent, submission time and sharing. Files are UTF-8 with BOM, and text that a spreadsheet would treat as a formula is neutralised.
- Admins and Super Admins see every teacher's classes, labelled "Class · Teacher". Teachers see only their own link's submissions; a filter value for someone else's class is ignored.

Statistics come from the stored effective score (`TestAttempt.Score / MaxScore`), so manual grade overrides are included.

## Existing data

- Attempts made before class codes have no class. They stay visible everywhere and are grouped as **Unassigned (before class codes)**. They are never guessed into a class.
- Existing assessment links keep working. Students just need a class code from now on.

## Codes

- 8 characters from `ABCDEFGHJKMNPQRSTUVWXYZ23456789` (no 0/O, 1/I/L), drawn with a cryptographic RNG: about 40 bits, so codes can't be guessed or enumerated in practice.
- A unique index on `StudentClasses.Code` is the collision guarantee. Creation and regeneration retry with a fresh code on the (very unlikely) collision.

## Migration `V6ClassCodes`

Additive only:
- new table `StudentClasses` (`Id`, `TeacherId`, `Name`, `LevelId`, `Code`, `IsActive`, `CreatedAt`, `CodeChangedAt`)
  - unique indexes on `Code` and on `(TeacherId, Name)`
  - foreign keys to `AspNetUsers` and `Levels` with `RESTRICT`
- new nullable column `TestAttempts.StudentClassId`, indexed, foreign key `RESTRICT`

Migration `V6ClassTimetable` (also additive) adds the nullable column `TeachingSchedules.StudentClassId`, an index and a foreign key `RESTRICT` to `StudentClasses`.

No existing column changes and no data is rewritten. `deploy/supabase-post-migration.sql` already grants on every table in the schema, so RLS and grants cover the new table.

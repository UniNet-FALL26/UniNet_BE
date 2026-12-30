# UniNet — Functional Requirements: Revised Detailed Descriptions

**Working copy for the Final Project Report | 30 December 2026**

The descriptions below are intended for direct insertion into the Functional Requirements section, not the Features or Business Rules sections. Existing section numbers refer to the earlier report structure. NEW indicates a proposed missing FR; grouped numbers cover closely related existing functions and may be split into separate rows if the report already separates them. Align numbering and BR identifiers with your revised document; the new revision was not available for comparison. The current local backend is the implementation reference, not the deployed system or a guarantee of frontend availability. API references are optional implementation notes and can be omitted from the final report.

**Terminology:** Project Creator is the original owner (team leader); Student, Assessor, Partner, Admin, Moderator and Accountant are system roles. Project lifecycle, recruitment, verification, assignment and payment statuses are independent. “Verified” means the project meets the official assessment rubric; “Completed” means project development is complete, not necessarily verified.

## A. Project lifecycle, team recruitment and documentation

### 3.5.1 — Create Project

- **Function Trigger:** Select Create Project and submit the creation form.
- **Actors:** Student
- **Data Requirements:** Project title, short description, optional logo and initial project information.
- **Validation / Preconditions:** Authenticated Student; required title and description follow the configured limits (title up to 200 characters; description up to 500).
- **Processing and Expected Result:** Create the project in Active status with Public visibility and Closed recruitment. Record the creator as the owner and an active project member. Set the start date from the creation time; the completion date is unset. No prior moderation approval is required.
- **Exception Handling:** Reject invalid data or inaccessible uploaded assets; no project is created on failure.
- **Implementation Reference:** `POST /api/project-hub`

### 3.5.2 — Discover Recruiting Projects

- **Function Trigger:** Open the project discovery screen.
- **Actors:** Student
- **Data Requirements:** Search, filters and pagination.
- **Validation / Preconditions:** Only publicly visible, recruiting, non-Hidden projects with an eligible project status and an unexpired recruitment period are discoverable.
- **Processing and Expected Result:** Return matching projects, recruiting positions, available capacity and relevant summary information. Exclude closed or expired recruitment and completed or Hidden projects.
- **Exception Handling:** Return an empty result if no projects match; reject invalid filters.
- **Implementation Reference:** `GET /api/project-hub/discover`

### 3.5.3 — View Project Details

- **Function Trigger:** Open a project or an associated assessment/report record.
- **Actors:** Student, Partner; authorized Admin, Moderator and Assessor through their respective workflows
- **Data Requirements:** Project identifier.
- **Validation / Preconditions:** Enforce project visibility and relationship-based access. Hidden projects remain accessible to their creator and active members, and to authorized staff through moderation; assessors access their assigned assessment snapshot.
- **Processing and Expected Result:** Return project introduction, technical information, members, resources, lifecycle, recruitment and available verification summary (status, score and date). Do not disclose inaccessible evidence or private data to unrelated users.
- **Exception Handling:** Return not found or access denied for unavailable or unauthorized projects.
- **Implementation Reference:** `GET /api/project-hub/{id}; admin assessment and community reporting detail APIs`

### 3.5.4 — View My Projects

- **Function Trigger:** Open My Projects.
- **Actors:** Student
- **Data Requirements:** Authenticated student identifier, filters.
- **Validation / Preconditions:** The user must be the creator or an eligible project member.
- **Processing and Expected Result:** Return the student's relevant projects with ownership/membership, status and recruitment information. Include Hidden projects where the student retains authorized access.
- **Exception Handling:** Return an empty list if no projects exist.
- **Implementation Reference:** `GET /api/project-hub/mine`

### 3.5.5 — Set Project Specialization

- **Function Trigger:** Select a specialization and save.
- **Actors:** Project Creator; authorized Admin
- **Data Requirements:** Project ID and specialization ID.
- **Validation / Preconditions:** The specialization must be active and valid; project changes must respect ownership and any applicable assessment/version restrictions.
- **Processing and Expected Result:** Store the selected specialization for the project. Use it when searching for eligible assessors; changing it does not retroactively rewrite an existing assessment snapshot.
- **Exception Handling:** Reject unknown/inactive specialization, unauthorized changes or changes conflicting with protected assessment state.
- **Implementation Reference:** `PUT /api/admin/projects/{projectId}/specialization; PATCH /api/project-hub/{id}`

### 3.5.6 — Update Project Information

- **Function Trigger:** Save changes from the project editor.
- **Actors:** Project Creator
- **Data Requirements:** Project ID and editable information such as title, descriptions, technologies, skills, documents, logo and links.
- **Validation / Preconditions:** Only the creator may update project information. Enforce field validation and applicable protection of assessment/version data. Start and completion dates are system-managed and cannot be manually edited.
- **Processing and Expected Result:** Persist permitted changes; create a new completed-project version where applicable. If the project is Hidden, the creator can edit its content but the status remains Hidden; editing does not reopen recruitment or re-enable assessment.
- **Exception Handling:** Reject unauthorized or invalid changes. Do not overwrite an existing assessment snapshot or alter lifecycle dates.
- **Implementation Reference:** `PATCH /api/project-hub/{id}; PUT /api/projects/{id}`

### 3.5.7 — Delete Project

- **Function Trigger:** Confirm deletion of a project.
- **Actors:** Project Creator
- **Data Requirements:** Project ID.
- **Validation / Preconditions:** Only the original creator may delete. The project must have no protected dependencies, including verification history, legacy moderation records, contribution records, other-user membership history, join requests or other blocking references. Hidden status alone does not prevent deletion.
- **Processing and Expected Result:** Delete the eligible project using existing persistence and relationship rules. A Hidden project can be deleted if all dependency checks pass.
- **Exception Handling:** Reject deletion for non-creators or projects with blocking history; retain the project and its data on rejection.
- **Implementation Reference:** `DELETE /api/project-hub/{id}; DELETE /api/projects/{id}`

### 3.5.8 — Complete Project

- **Function Trigger:** Confirm that the project is completed.
- **Actors:** Project Creator
- **Data Requirements:** Project ID.
- **Validation / Preconditions:** Creator only; eligible unfinished project, not Hidden or already completed; respect active lifecycle restrictions.
- **Processing and Expected Result:** Change status to Completed, record completion time once, close recruitment and expire pending recruitment applications. Preserve historical data and establish the completed project version. Completion does not automatically confer verification.
- **Exception Handling:** Reject invalid lifecycle transition; do not manually change historical start/end dates.
- **Implementation Reference:** `POST /api/project-hub/{id}/complete`

### 3.6.1 — Publish or Update Recruitment

- **Function Trigger:** Open, modify or close recruitment.
- **Actors:** Project Creator
- **Data Requirements:** Project ID; positions, skills, required member quantities, optional deadline and recruitment state.
- **Validation / Preconditions:** Eligible Active project; owner only; not Hidden. Validate unique positions, 1–50 positions, capacity 1–1,000 per position, and future deadline if supplied.
- **Processing and Expected Result:** Publish/update recruiting positions and capacity, or close recruitment. Preserve accepted membership and expire relevant pending applications when recruitment closes.
- **Exception Handling:** Reject inconsistent capacity, invalid dates or positions and unauthorized operations.
- **Implementation Reference:** `PUT /api/project-hub/{id}/recruitment`

### 3.6.2 — Apply for a Project Position

- **Function Trigger:** Choose a recruiting position and submit an application.
- **Actors:** Student
- **Data Requirements:** Project and position IDs; application information.
- **Validation / Preconditions:** Project is public and recruiting, deadline valid; position has available capacity. Applicant is not the creator, active member or duplicate pending applicant.
- **Processing and Expected Result:** Create a Pending application for the chosen position. Do not create membership until the creator accepts. Capacity is checked again at acceptance.
- **Exception Handling:** Reject closed/full position, duplicate or unauthorized application; return position-full feedback when applicable.
- **Implementation Reference:** `POST /api/project-hub/{id}/requests; POST /api/projects/{projectId}/join-requests`

### 3.6.3 — Invite Student to Project

- **Function Trigger:** Select a student and send an invitation.
- **Actors:** Project Creator
- **Data Requirements:** Project and invitee identifiers; invitation information.
- **Validation / Preconditions:** Creator only; active eligible friend, not self, not active member or already pending invitee. Project status must permit invitation; Hidden is excluded; applicable assessment/version locks are enforced.
- **Processing and Expected Result:** Create a pending direct invitation independently of open recruitment. The invitation does not reserve a recruiting position; membership is created only when accepted.
- **Exception Handling:** Reject duplicate, inaccessible or ineligible invitations.
- **Implementation Reference:** `POST /api/projects/{projectId}/invitations; POST /api/project-hub/{id}/requests`

### 3.6.4–3.6.5 — View Project Requests / My Applications and Invitations

- **Function Trigger:** Open the relevant request list.
- **Actors:** Project Creator, Student
- **Data Requirements:** Project ID or authenticated student; filters.
- **Validation / Preconditions:** Creator can manage project requests; students may read their own sent/received requests.
- **Processing and Expected Result:** Return application/invitation types, participants, status, position where relevant and history. Keep pending and resolved requests distinguishable.
- **Exception Handling:** Reject access to another user's restricted request records.
- **Implementation Reference:** `GET /api/project-hub/{id}/requests; GET /api/project-hub/requests/mine; project invitation/join-request list APIs`

### 3.6.6 — Accept or Reject Application

- **Function Trigger:** Select a pending application and decide.
- **Actors:** Project Creator
- **Data Requirements:** Request ID and acceptance/rejection decision.
- **Validation / Preconditions:** Creator only; request pending. For acceptance, project/position remains eligible and capacity is rechecked.
- **Processing and Expected Result:** On acceptance, create or reactivate eligible membership and update the request atomically. On rejection, resolve the request without adding membership.
- **Exception Handling:** Reject stale decisions or full positions; do not exceed recruitment capacity even when requests are accepted concurrently.
- **Implementation Reference:** `POST /api/project-hub/requests/{requestId}/decision; PATCH /api/projects/join-requests/{requestId}/accept or /reject`

### 3.6.7 — Accept or Decline Invitation

- **Function Trigger:** Respond to an invitation.
- **Actors:** Invited Student
- **Data Requirements:** Invitation ID and decision.
- **Validation / Preconditions:** Only the invited student, pending invitation, eligible project and membership.
- **Processing and Expected Result:** Acceptance creates/reactivates membership; rejection resolves invitation without joining. Preserve invitation history.
- **Exception Handling:** Reject stale, duplicate or ineligible decisions.
- **Implementation Reference:** `PATCH /api/projects/invitations/{invitationId}/accept or /reject`

### 3.6.8 — Cancel Application or Invitation

- **Function Trigger:** Cancel a pending request.
- **Actors:** Request Sender
- **Data Requirements:** Application or invitation ID.
- **Validation / Preconditions:** Only authorized sender; request remains pending.
- **Processing and Expected Result:** Mark the request cancelled without creating or removing membership. Retain history.
- **Exception Handling:** Reject already resolved requests or unauthorized cancellation.
- **Implementation Reference:** `PATCH /api/projects/join-requests/{requestId}/cancel; PATCH /api/projects/invitations/{invitationId}/cancel`

### 3.6.9–3.6.11 — View Members / Find Invitees / Manage Member Details

- **Function Trigger:** Open members/people or save membership information.
- **Actors:** Student; Project Creator for management
- **Data Requirements:** Project ID; optional search; member user ID and permitted role/detail fields.
- **Validation / Preconditions:** Visibility follows project access. Management requires creator authority and eligible membership/project state; Hidden projects allow viewing, not team mutation.
- **Processing and Expected Result:** Return authorized members and eligible invitees. Update allowed member details without changing creator ownership or bypassing dedicated leave/kick operations.
- **Exception Handling:** Reject unauthorized access, invalid member or protected state.
- **Implementation Reference:** `GET /api/projects/{projectId}/members; GET /api/project-hub/people; PATCH /api/project-hub/{id}/members/{userId}`

### 3.6.12 — Recommend Potential Members

- **Function Trigger:** Request member recommendations.
- **Actors:** Project Creator
- **Data Requirements:** Project identifier and recruiting/skill context.
- **Validation / Preconditions:** Project and requester must be eligible under recommendation permissions.
- **Processing and Expected Result:** Return suitable candidates based on project skill/position information. Recommendation does not automatically invite or join candidates.
- **Exception Handling:** Return empty results if no suitable candidate exists.
- **Implementation Reference:** `GET /api/projects/{projectId}/recommended-members`

### NEW (3.6.13) — Leave Project

- **Function Trigger:** Confirm Leave Project.
- **Actors:** Active Project Member
- **Data Requirements:** Project ID.
- **Validation / Preconditions:** Project must be Active; user is an active non-creator member. Creator cannot leave their own project.
- **Processing and Expected Result:** Mark the membership as left, record the departure time and remove active membership privileges while retaining history.
- **Exception Handling:** Reject leaving a Completed, Hidden, or otherwise non-Active project, non-member or creator.
- **Implementation Reference:** `PATCH /api/projects/{projectId}/leave`

### NEW (3.6.14) — Remove Project Member

- **Function Trigger:** Confirm removal of a team member.
- **Actors:** Project Creator
- **Data Requirements:** Project ID and target member user ID.
- **Validation / Preconditions:** Only creator; project Active; target is active member and is not the creator.
- **Processing and Expected Result:** Mark membership as removed/left and retain historical participation while revoking active member access.
- **Exception Handling:** Reject self-kick/creator removal, non-active members, non-Active project or unauthorized actor.
- **Implementation Reference:** `PATCH /api/projects/{projectId}/members/{userId}/kick`

### 3.7.1–3.7.3 — View and Maintain Project Documentation and Resources

- **Function Trigger:** Open project documentation or save/upload project content.
- **Actors:** Authorized Viewer; Project Creator for edits
- **Data Requirements:** Project ID; detailed description, technologies, scope, milestones, documents and supported resource metadata.
- **Validation / Preconditions:** Viewer must have access; only creator may perform project content mutations, including content edits on Hidden projects. Asset ownership/type and relevant field restrictions apply.
- **Processing and Expected Result:** Return permitted documentation; persist valid edits and resources. Preserve historical version snapshots. System-managed lifecycle dates remain unchanged.
- **Exception Handling:** Reject unauthorized or invalid resource requests; no protected history is overwritten.
- **Implementation Reference:** `GET/PATCH /api/project-hub/{id}; POST /api/project-hub/{id}/resources/{kind}`

### 3.9 — Maintain Personal Project Review

- **Function Trigger:** Submit or update personal review.
- **Actors:** Eligible Student
- **Data Requirements:** Project ID and review fields.
- **Validation / Preconditions:** User must have eligible project relationship and project state. Hidden project review mutation is not permitted.
- **Processing and Expected Result:** Store the student's personal review without replacing official assessor verification or score.
- **Exception Handling:** Reject ineligible project, user or invalid data.
- **Implementation Reference:** `PUT /api/project-hub/{id}/review`


## B. Project reporting and moderation (replace the obsolete project approval functions)

### 3.10.1 (replace old moderation) — Report Recruiting Project

- **Function Trigger:** Select Report Project and submit reason.
- **Actors:** Student
- **Data Requirements:** Project ID, reason category or explanation.
- **Validation / Preconditions:** Project must be publicly recruiting with eligible status and unexpired recruitment; not the reporter's own project, not verified, and no duplicate unresolved report by the reporter.
- **Processing and Expected Result:** Create a project-related reported-content record for staff review. Submission itself does not hide the project.
- **Exception Handling:** Reject non-recruiting, completed/verified, Hidden, self-owned or duplicate cases.
- **Implementation Reference:** `POST /api/project-hub/{id}/report`

### 3.10.2 — View Reported Projects

- **Function Trigger:** Open moderation report queue.
- **Actors:** Admin, Moderator
- **Data Requirements:** Status/type filters and pagination where supported.
- **Validation / Preconditions:** Actor must possess report moderation authority.
- **Processing and Expected Result:** Return community report records including project reports, identifiers, reasons and handling status for investigation.
- **Exception Handling:** Reject unauthorized access; return empty list when no matching reports.
- **Implementation Reference:** `GET /api/community/reports`

### 3.10.3 — View Reported Project Details

- **Function Trigger:** Select a project report.
- **Actors:** Admin, Moderator
- **Data Requirements:** Report ID.
- **Validation / Preconditions:** Authorized moderation actor.
- **Processing and Expected Result:** Return report details and relevant full project context, including technical information, resources and evidence, so the actor can investigate even if the project is Hidden.
- **Exception Handling:** Return unavailable or access denied for invalid report or actor.
- **Implementation Reference:** `GET /api/community/reports/{reportId}`

### 3.10.4 — Resolve Project Report

- **Function Trigger:** Submit moderation decision on report.
- **Actors:** Admin, Moderator
- **Data Requirements:** Report ID, decision and applicable handling information.
- **Validation / Preconditions:** Authorized staff; report eligible for review. Hiding must not conflict with pending assessment or protected verified history.
- **Processing and Expected Result:** Resolve the report. When the decision requires hiding, set ProjectStatus to Hidden and close recruitment; exclude it from discovery and assessment. Preserve creator/member read access and permit creator-only content edits and conditional deletion. Do not automatically delete project.
- **Exception Handling:** Reject invalid decisions, protected verification state or unauthorized users; preserve previous state on failure.
- **Implementation Reference:** `PATCH /api/community/reports/{reportId}/review`

## C. Project verification request and scheduling

### 3.11.1 — Create Project Verification Request

- **Function Trigger:** Select a verification package and request assessment for a completed project.
- **Actors:** Project Creator (Student)
- **Data Requirements:** Project ID and valid verification package.
- **Validation / Preconditions:** Only creator; Completed project, not Hidden; eligible active verification package for the role; no concurrent Pending request for the project. Specialization is required for matching assessors.
- **Processing and Expected Result:** Create Pending verification and pin the project version and rubric used for evaluation. The request is not an assignment: booking and payment must also be completed.
- **Exception Handling:** Reject duplicate pending requests, ineligible project/package or unauthorized actor.
- **Implementation Reference:** `POST /api/projects/{projectId}/verifications`

### 3.11.2–3.11.3 — View Verification Requests and Request Details

- **Function Trigger:** Open project verification history or choose a request.
- **Actors:** Student with permitted project access
- **Data Requirements:** Project ID, verification ID, filters.
- **Validation / Preconditions:** Authorized owner or other eligible viewer of the project's verification information.
- **Processing and Expected Result:** Return request history/details, pinned project version, verification status, schedule, assignment, payment information and result where available. Distinguish Pending, Verified, Failed and Cancelled; display history without rewriting earlier attempts.
- **Exception Handling:** Return no result or access denied if invalid or inaccessible.
- **Implementation Reference:** `GET /api/projects/{projectId}/verifications; GET /api/projects/my/verifications; GET /api/projects/verifications/{verificationId}`

### 3.11.4 — Find Available Verification Meeting Slots

- **Function Trigger:** Select a date or date range for assessment.
- **Actors:** Project Creator (Student)
- **Data Requirements:** Verification ID, time range.
- **Validation / Preconditions:** Eligible Pending request with project specialization; active matching assessors have registered free time. Use Vietnam time; current configuration 08:00–22:00 Monday–Sunday, 60-minute slots, minimum 60-minute notice, 30-day booking horizon and allowed query range up to 31 days.
- **Processing and Expected Result:** Generate complete non-overlapping one-hour slots from assessor availability windows. Exclude conflicting active assignments and active holds, and dates outside applicable limits. Return available slots without confirming a booking.
- **Exception Handling:** Return empty availability if no suitable assessor/slot; reject invalid range.
- **Implementation Reference:** `GET /api/projects/verifications/{verificationId}/meeting-slots`

### 3.11.5 — Reserve or Change Verification Meeting Slot

- **Function Trigger:** Choose a slot or reschedule before successful payment.
- **Actors:** Project Creator
- **Data Requirements:** Verification ID and chosen slot.
- **Validation / Preconditions:** Pending eligible request; selected slot is still available. Changing is allowed only before accepted successful payment, subject to reconciliation/closure of any existing checkout. Recheck specialization, availability and concurrency.
- **Processing and Expected Result:** Reserve a candidate and slot for the configured hold duration (currently 30 minutes). Allow payment during the hold. An unpaid hold is not a confirmed assignment; expire/release it when appropriate. On valid reschedule, protect against double-booking or stale payments.
- **Exception Handling:** Reject unavailable slot, already-paid request or unsafe checkout state; require user to select another slot or reconcile.
- **Implementation Reference:** `PUT /api/projects/verifications/{verificationId}/meeting`

### 3.11.6 — Cancel Verification Request

- **Function Trigger:** Confirm request cancellation.
- **Actors:** Project Creator; Admin for exceptional paid cases
- **Data Requirements:** Verification ID; applicable cancellation details.
- **Validation / Preconditions:** Only authorized actor; normal student cancellation is subject to request/booking/payment state. Accepted payment requires controlled administration/refund handling.
- **Processing and Expected Result:** Cancel eligible request, release unneeded reservation and prevent further assignment. If funds have been received, follow reconciliation and refund procedures instead of discarding payment information.
- **Exception Handling:** Reject cancellation when state does not permit it or require Admin review; avoid losing payment or assignment history.
- **Implementation Reference:** `PATCH /api/projects/verifications/{verificationId}/cancel; POST /api/admin/project-verifications/{verificationId}/cancel-and-refund`

### 3.11.7 — View Project Verification Result

- **Function Trigger:** Open assessment result after report submission.
- **Actors:** Project Creator, eligible team member and other authorized viewer
- **Data Requirements:** Verification ID.
- **Validation / Preconditions:** Viewer has permission; official report must exist for a final result.
- **Processing and Expected Result:** Return final status, weighted score, verification date, assessor identity and allowed detailed report. A failed attempt remains in history and does not prevent later eligible reassessment; existing result is tied to the evaluated version.
- **Exception Handling:** If report not submitted, return pending/no result rather than fabricating a score. Restrict report detail for unauthorized viewers.
- **Implementation Reference:** `GET /api/projects/verifications/{verificationId}/result`

### 3.12.1–3.12.3 — View, Register, Update and Delete Assessor Availability

- **Function Trigger:** Open calendar, create/edit a free time window or remove availability.
- **Actors:** Assessor
- **Data Requirements:** Availability ID, date and start/end times.
- **Validation / Preconditions:** Assessor's own availability; correct dates and time order, configured working window and booking constraints; prevent changes that invalidate protected holds or assignments.
- **Processing and Expected Result:** List own availability and persist valid availability changes. Make eligible slots visible to students only when specialization and scheduling rules are met; deletion removes uncommitted availability from matching.
- **Exception Handling:** Reject overlapping/invalid windows or changes conflicting with protected commitments.
- **Implementation Reference:** `GET/POST /api/verificators/me/availability; PUT/DELETE /api/verificators/me/availability/{id}`

## D. Assessor assignment and availability

### 3.12.4 — Manage Assessor Specializations

- **Function Trigger:** Select or update assessor expertise.
- **Actors:** Assessor; Admin
- **Data Requirements:** Assessor ID where Admin acts; specialization IDs.
- **Validation / Preconditions:** Only own profile or authorized Admin; active catalog specializations, up to 30 selections; respect existing pending commitments. Admin cannot deactivate a specialization still required by assessor/project assignment relationships.
- **Processing and Expected Result:** Store validated specialization associations and use them for matching. Existing assignments and version snapshots are not retroactively reassigned.
- **Exception Handling:** Reject inactive/duplicate-invalid IDs or removal inconsistent with active commitments.
- **Implementation Reference:** `PUT /api/profile/assessor; GET/PUT /api/admin/assessors/{userId}/specializations`

### 3.12.5 — Automatically Assign Assessor

- **Function Trigger:** A valid paid booking becomes eligible for assignment; worker checks recoverable pending cases.
- **Actors:** System (payment confirmation and background worker)
- **Data Requirements:** Verification, chosen slot, specialization, accepted payment and available assessor candidates.
- **Validation / Preconditions:** All three essential conditions: matching active specialization, registered and conflict-free availability for the selected slot, and successful verified payment. Also validate project/request eligibility, assessor role/account and absence of conflicts such as project membership.
- **Processing and Expected Result:** Recheck candidates under concurrency protection. Allocate eligible assessor using workload balancing (active assignments and holds, historical assignment count and deterministic tie-breakers). Confirm booking and create assignment once. Preserve payment and reservation state for controlled recovery when not immediately assignable.
- **Exception Handling:** If any essential condition is missing, do not assign. If valid payment cannot be matched safely, flag for reconciliation, recovery/replacement or refund; no double-booking or duplicate assignment.
- **Implementation Reference:** `Assignment service; payment confirmation; background assignment/recovery worker`

### 3.12.6 — View Assessment Assignments

- **Function Trigger:** Open assignment list or details.
- **Actors:** Assessor, Admin
- **Data Requirements:** Assignment ID, filter parameters.
- **Validation / Preconditions:** Assessor may access own authorized assignments; Admin can access all permitted assignment records.
- **Processing and Expected Result:** Return assigned project/version, scheduling, payment-related status where permitted, report/deadline and assessor information needed for assessment management. Admin can view full assessment project information through administration.
- **Exception Handling:** Reject unauthorized assignment access; return empty list if no records.
- **Implementation Reference:** `GET /api/assignments; GET /api/assignments/me; GET /api/assignments/{id}`

### 3.12.7 — Find Candidates and Manage Assignment / Replacement

- **Function Trigger:** Review an unassigned or eligible reassignment case and select a replacement.
- **Actors:** Admin
- **Data Requirements:** Verification/assignment ID, assessor ID, reason and scheduling data as applicable.
- **Validation / Preconditions:** Admin authority; appropriate request/assignment state; matching specialization, payment and conflict-free availability for meeting replacements. For overdue report work after the meeting, apply the separate report-reassignment eligibility rules.
- **Processing and Expected Result:** Return eligible assessor candidates and perform controlled assignment or replacement. Preserve previous assignment history; transfer responsibility without duplicate credits or overlapping bookings.
- **Exception Handling:** Reject ineligible candidates or stale assignment; if no replacement is possible follow cancellation/refund policy.
- **Implementation Reference:** `GET /api/assignments/availability; POST /api/assignments; PUT /api/assignments/{id}; POST /api/assignments/{id}/replace`

### NEW (3.12.8) — Cancel Assigned Assessment

- **Function Trigger:** Confirm cancellation and provide a reason.
- **Actors:** Assessor
- **Data Requirements:** Assignment ID, cancellation reason (1–2,000 characters).
- **Validation / Preconditions:** Only assigned assessor; eligible assignment before meeting begins and without a submitted final report.
- **Processing and Expected Result:** Record cancellation reason and state, release responsibility, notify/flag for Admin replacement. Attempt replacement for the original future slot within the applicable 24-hour cancellation window. If replacement is unavailable, follow refund handling. No assessor payout for cancelled assignment.
- **Exception Handling:** Reject missing reason or cancellation after permitted stage; retain history.
- **Implementation Reference:** `POST /api/assignments/{id}/cancel`

### NEW (3.12.9) — View Assessor Assessment Statistics

- **Function Trigger:** Open assessor statistics or Admin aggregate view.
- **Actors:** Assessor, Admin
- **Data Requirements:** Assessor ID where applicable; reporting period.
- **Validation / Preconditions:** Assessor sees own data; Admin may see individual/all assessors.
- **Processing and Expected Result:** Return current and previous weekly/monthly counts and change metrics based on Vietnam time (week Monday–Sunday). Count completed sessions in the relevant cohort; report active/overdue workload separately and exclude cancelled/replaced assignments from eligible counts. Percentage change is null when previous count is zero and current positive; zero if both zero.
- **Exception Handling:** Return zero counts for empty periods; reject unauthorized/invalid assessor selection.
- **Implementation Reference:** `GET /api/assignments/me/statistics; GET /api/assignments/statistics/{assessorId}; GET /api/assignments/statistics`

### 3.13.1–3.13.2 — View, Prepare and Join Verification Meeting

- **Function Trigger:** Open confirmed meeting or join.
- **Actors:** Assigned Assessor, Project Creator and active eligible project members
- **Data Requirements:** Assignment ID; meeting details.
- **Validation / Preconditions:** Authorized participant; booking confirmed, meeting not ended. UI may display joining controls only from scheduled start; do not confuse UI display rule with API authorization.
- **Processing and Expected Result:** Return/create meeting details and provide authorized participants with access to the assessment session. All eligible active project members may join; they do not gain assessor control.
- **Exception Handling:** Reject unauthorized users, missing or ended meeting and invalid assignment.
- **Implementation Reference:** `GET/POST /api/assignments/{assignmentId}/meeting; POST /api/assignments/{assignmentId}/meeting/join`

## E. Meeting and assessment report

### 3.13.3 — Start and End Verification Meeting

- **Function Trigger:** Select Start Assessment or End Meeting.
- **Actors:** Assigned Assessor
- **Data Requirements:** Assignment ID.
- **Validation / Preconditions:** Only assigned assessor; valid confirmed assignment; start not before scheduled time, end only after start.
- **Processing and Expected Result:** Record actual meeting start/end. Starting assessment enables official report submission under other eligibility checks. The actual end determines the final report deadline.
- **Exception Handling:** Reject unauthorized, premature or invalid transition; avoid duplicate state transitions.
- **Implementation Reference:** `POST /api/verificator/assignments/{assignmentId}/meeting/start or /end`

### 3.13.4 — View Verification Rubric

- **Function Trigger:** Open rubric or assessment report editor.
- **Actors:** Assessor, Student, Partner, Admin
- **Data Requirements:** Rubric/version context.
- **Validation / Preconditions:** Authorized actor; use rubric version pinned to the assessment where applicable.
- **Processing and Expected Result:** Return evaluation criteria, weights, mandatory conditions, passing threshold and input requirements. Do not use client-side hardcoded changes to overwrite the official version.
- **Exception Handling:** Return error for unavailable rubric context.
- **Implementation Reference:** `GET /api/reports/rubric`

### 3.13.5 — Submit Official Verification Report

- **Function Trigger:** Confirm final assessment report submission.
- **Actors:** Assigned Assessor
- **Data Requirements:** Assignment ID, criterion scores and reasons, mandatory-condition decisions and reasons, findings, recommendations, optional evidence references.
- **Validation / Preconditions:** Assignment eligible (Assigned or Overdue, not replaced/cancelled), meeting started, verification Pending, no previous final report. Each configured criterion and mandatory condition appears exactly once; criterion score 0–100 (up to two decimals), reasons 1–4,000 characters, findings 1–30,000, recommendations 1–10,000; optional evidence text within limit. No summary field required.
- **Processing and Expected Result:** Compute score from pinned rubric: requirements 12.5%, architecture 18.75%, functionality 25%, testing 18.75%, security 12.5%, documentation 6.25%, applicability 6.25%. Award Verified only when weighted score >= 65 AND all three mandatory conditions pass (reviewable evidence, core functionality and no copyright violation); otherwise Failed. Persist final report and assessed version, complete assignment and trigger eligible commission credit once. Final report is not a draft and cannot be overwritten.
- **Exception Handling:** Reject invalid/missing scores or conditions, unauthorized submission, duplicate report or incompatible payment/payout state; avoid partial finalization.
- **Implementation Reference:** `POST /api/reports`

### 3.13.6 — View Official Verification Report

- **Function Trigger:** Open a report from assessment or project information.
- **Actors:** Assigned Assessor, authorized project viewer, Admin; Partner subject to access
- **Data Requirements:** Report ID or assignment ID.
- **Validation / Preconditions:** Detailed data available to authorized assessment/project participants and Admin; public/other readers are restricted to permitted summaries.
- **Processing and Expected Result:** Return official criteria, mandatory checks, scores, findings, recommendations, assessor, evaluated version and report dates according to authorization.
- **Exception Handling:** Return not found for missing report; restrict fields or deny inaccessible records.
- **Implementation Reference:** `GET /api/report/{assignmentId}; GET /api/reports/{reportId}`

### NEW (3.13.7) — Save and View Report Draft

- **Function Trigger:** Save progress or open draft.
- **Actors:** Assigned Assessor; authorized draft readers
- **Data Requirements:** Assignment ID and partial report content.
- **Validation / Preconditions:** Assessor is assigned and request still eligible; no final report that would prevent editing. Draft validation allows incomplete assessment fields; readers must have authorization.
- **Processing and Expected Result:** Persist editable draft independently of official report. Authorized project viewers may see the draft as draft; it does not change verification status, complete assignment or release commission.
- **Exception Handling:** Reject unauthorized or invalid draft and mutations after finalization.
- **Implementation Reference:** `PUT/GET /api/reports/assignments/{assignmentId}/draft`

### NEW (3.13.8) — Track Report Deadline and Overdue Assessment

- **Function Trigger:** View assessment; actual meeting ends; worker evaluates due time.
- **Actors:** System, Assessor, Admin
- **Data Requirements:** Assignment, scheduled/actual meeting end, current time and report status.
- **Validation / Preconditions:** For an unfinished report, deadline is actual end + 48 hours; use scheduled end + 48 hours as estimate until actual end exists. Applicable reminders and replacement eligibility follow configured workflow.
- **Processing and Expected Result:** Expose deadline and reminder information; mark overdue if deadline passes without report. Allow overdue assessor to submit until replaced; escalate for Admin replacement according to the workflow (24 hours after overdue marker). Preserve assignment history and avoid duplicate settlement.
- **Exception Handling:** Do not mark completed reports overdue. If reassigned, old assessor cannot finalize that assignment.
- **Implementation Reference:** `Assignment detail; admin overdue queue; deadline monitoring worker`


## F. Assessment payment, reconciliation and refunds

### 3.14.1 — Create or Renew Verification Payment Checkout

- **Function Trigger:** Select Pay or reopen an expired unpaid payment link.
- **Actors:** Project Creator
- **Data Requirements:** Verification ID, current booking/hold, transaction information.
- **Validation / Preconditions:** Eligible pending verification and payment state; valid booking/hold; no already accepted payment. Reconcile or close stale checkout before renewing. Use active package price and configured commission.
- **Processing and Expected Result:** Create PayOS checkout for the expected amount, persist transaction reference and snapshot applied commission rate. Renew eligible expired links without accepting two payments for one request. Return checkout URL and payment state.
- **Exception Handling:** Reject invalid booking, already-paid request, or unresolved gateway state requiring reconciliation. Do not mark paid on checkout creation.
- **Implementation Reference:** `POST /api/project-verifications/{verificationId}/payments; POST /api/project-verifications/{verificationId}/payments/renew`

### 3.14.2 — View Verification Payment History and Status

- **Function Trigger:** Open payment information or return from gateway.
- **Actors:** Project Creator
- **Data Requirements:** Verification ID, optional transaction ID.
- **Validation / Preconditions:** Authorized owner of verification request.
- **Processing and Expected Result:** Return transaction history, expected amount, gateway-related status, accepted payment and checkout availability. Support reconciliation for uncertain payment status. Redirect/return URL alone is not authoritative confirmation.
- **Exception Handling:** Return missing transaction or unauthorized access; show pending/review state when confirmation is unavailable.
- **Implementation Reference:** `GET /api/project-verifications/{verificationId}/payments; GET /api/project-verifications/{verificationId}/payments/{transactionId}; POST .../{transactionId}/reconcile`

### 3.14.3 — Process PayOS Payment Notification and Amount Mismatch

- **Function Trigger:** Receive signed payment webhook or reconcile provider transaction.
- **Actors:** System; PayOS
- **Data Requirements:** Gateway transaction/order reference, amount, signature and provider status.
- **Validation / Preconditions:** Verify signature and match transaction; enforce idempotent processing; never trust browser-provided success alone.
- **Processing and Expected Result:** Record actual received amount. Exact eligible payment can confirm a valid booking. Underpayment does not confirm assessment; handle received funds through controlled review/refund. Overpayment can confirm the valid eligible booking for expected amount with excess recorded for refund. Duplicate payments are recorded for return without new assignment. If booking expired or changed, flag received funds for reconciliation/recovery/refund instead of blindly confirming.
- **Exception Handling:** Reject invalid signature or unknown reference; preserve transaction evidence for legitimate mismatches and avoid duplicate assignment/commission.
- **Implementation Reference:** `POST /api/webhooks/payos; payment reconciliation services`

### 3.14.4–3.14.5 — Monitor Verification Requests and View Administrative Detail

- **Function Trigger:** Open verification management list/detail.
- **Actors:** Admin
- **Data Requirements:** Verification ID; relevant list filters.
- **Validation / Preconditions:** Admin authorization.
- **Processing and Expected Result:** Return requests by status, pending assignment and overdue categories, complete project/version details, assessment assignments, meetings, payment/reconciliation state and official reports where available. Preserve earlier attempts and distinguish verification status from payment and assignment status.
- **Exception Handling:** Return empty list or not found; deny unauthorized access.
- **Implementation Reference:** `GET /api/admin/project-verifications; GET .../pending-assignment; GET .../overdue; GET .../{verificationId}; GET .../{verificationId}/reports`

### 3.14.6 — Reconcile Uncertain Verification Payment

- **Function Trigger:** Initiate reconciliation after uncertain gateway state.
- **Actors:** Admin; project creator for own eligible transaction
- **Data Requirements:** Verification ID, transaction ID.
- **Validation / Preconditions:** Authorized actor; known payment reference; eligible reconciliation state.
- **Processing and Expected Result:** Retrieve provider-confirmed payment evidence and apply the same amount, eligibility and idempotency rules as notification processing. Update correct transaction/verification state or mark for review; never invent successful payment.
- **Exception Handling:** Return provider unavailable or unresolved review state; do not confirm booking without trustworthy payment evidence.
- **Implementation Reference:** `POST /api/admin/project-verifications/{verificationId}/payments/{transactionId}/reconcile; POST /api/project-verifications/{verificationId}/payments/{transactionId}/reconcile`

### 3.14.7 — Recover Paid Booking

- **Function Trigger:** Review payment received but booking not confirmed; trigger recovery.
- **Actors:** Admin
- **Data Requirements:** Verification ID, related paid transaction.
- **Validation / Preconditions:** Admin authority; payment accepted/eligible, request recoverable, original slot still in future, matching assessor and available capacity; no duplicate booking/assignment or blocking refund.
- **Processing and Expected Result:** Revalidate payment and reservation, recover a compatible candidate for the original slot if safe and confirm assignment. Preserve original payment history and prevent double charging. If unsafe, continue controlled refund or admin review.
- **Exception Handling:** Reject expired/conflicting slot, invalid payment or already resolved case; do not fabricate availability.
- **Implementation Reference:** `POST /api/admin/project-verifications/{verificationId}/recover-paid-booking`

### 3.14.8 — Cancel and Refund Verification Payment

- **Function Trigger:** Cancel paid assessment when replacement/recovery is impossible, or process excess/duplicate funds.
- **Actors:** Admin, Accountant (finance permission)
- **Data Requirements:** Verification/transaction ID, reason, refundable amount, approval and transfer confirmation.
- **Validation / Preconditions:** Authorization by role and finance permission; actual eligible refundable amount; no duplicate refund; verify transfer/source evidence. Cancellation and processing must respect completed reports and settlement state.
- **Processing and Expected Result:** Cancel applicable request/assignment and initiate refund workflow, recording reasons and preserving payments. Finance staff review and confirm actual refund with evidence. Excess refunds are limited to excess amount; duplicate payment refunds are distinct from valid booking. No reassigned/cancelled assessor receives unearned payout.
- **Exception Handling:** Reject refund beyond eligible amount, duplicate confirmation or invalid state; retain record when gateway/source unavailable.
- **Implementation Reference:** `POST /api/admin/project-verifications/{verificationId}/cancel-and-refund; GET/POST /api/admin/finance/refunds; POST .../{id}/review and .../{id}/confirm`

## G. Project versions, portfolios and applications

### NEW (3.25.1) — Create and Preserve Completed Project Versions

- **Function Trigger:** Complete project or save version-relevant changes after completion.
- **Actors:** System; Project Creator initiates relevant edits
- **Data Requirements:** Project ID, version-relevant project content and evidence references.
- **Validation / Preconditions:** Eligible completed project; creator-only edits; protected pending-assessment/version rules apply.
- **Processing and Expected Result:** Establish initial completed version and create a subsequent version on qualifying content changes. Preserve historical snapshots without rewriting earlier official assessment results. A new version is not automatically verified.
- **Exception Handling:** Reject unauthorized or invalid edit; do not overwrite an existing historical version.
- **Implementation Reference:** `Project hub completion/update/version services`

### NEW (3.25.2) — View Project Version History and Detail

- **Function Trigger:** Open Versions and select version.
- **Actors:** Authorized Student, Partner, Assessor, Admin
- **Data Requirements:** Project ID and version number.
- **Validation / Preconditions:** Actor must meet object-level visibility, membership, assignment or administrative access checks.
- **Processing and Expected Result:** Return available version history, selected immutable project snapshot and associated verification metadata where available. Show version-specific score/status rather than attributing old result to a changed version.
- **Exception Handling:** Return not found or access denied for inaccessible version.
- **Implementation Reference:** `GET /api/project-hub/{id}/versions; GET /api/project-hub/{id}/versions/{version}`

### NEW (3.25.3) — View Changes between Project Versions

- **Function Trigger:** Open version changes.
- **Actors:** Authorized Student, Partner, Assessor, Admin
- **Data Requirements:** Project ID and version number.
- **Validation / Preconditions:** Selected version and comparison baseline must be accessible under version visibility rules.
- **Processing and Expected Result:** Return changes relative to the applicable prior snapshot, with previous/current values where supported; preserve both versions unchanged.
- **Exception Handling:** Return applicable no-comparison/empty information for initial version; reject unauthorized version.
- **Implementation Reference:** `GET /api/project-hub/{id}/versions/{version}/changes`

### 3.3.6–3.3.9 (update) — Configure Portfolio/CV with Project Versions

- **Function Trigger:** Add/edit portfolio project selection and publish or save the portfolio.
- **Actors:** Student
- **Data Requirements:** Portfolio content, presentation settings and selected project/version identifiers.
- **Validation / Preconditions:** Student owns portfolio; project must be eligible and Completed with valid creator/member relationship and accessible version. Verification is not required for selection; no misleading verified badge on unverified/failed version.
- **Processing and Expected Result:** Save selected version reference and presentation/display settings. Portfolio can include unverified, failed and verified completed projects. Show true verification metadata for selected version when available. Application submissions preserve the relevant portfolio/project snapshot.
- **Exception Handling:** Reject ineligible/inaccessible project version, invalid portfolio content or unauthorized updates.
- **Implementation Reference:** `GET /api/profile/portfolio/me/eligible-projects; PUT /api/profile/portfolio/me; PUT /api/profile/portfolio/editor/me; PUT /api/profile/portfolio/display/me`

### 3.3.4–3.3.5 (update) — View Own and Public Portfolio with Project Assessment Information

- **Function Trigger:** Open own portfolio or published portfolio link.
- **Actors:** Student, authorized public viewer
- **Data Requirements:** Profile ID and portfolio display state.
- **Validation / Preconditions:** Owner may view own portfolio; public access follows published visibility and selected content rules.
- **Processing and Expected Result:** Return saved portfolio content and selected version-specific project verification metadata when present, including score/date and assessor reference where available. Do not substitute latest live project content for an older selected version or imply verification for unknown status.
- **Exception Handling:** Return unavailable/hidden portfolio according to visibility; omit missing verification metadata rather than inventing a result.
- **Implementation Reference:** `GET /api/profile/portfolio/me; GET /api/profile/portfolio/{profileId}`

### 3.15–3.16 (affected application FR) — Submit and Review Job Application with Portfolio Snapshot

- **Function Trigger:** Student submits application; Partner opens applicant detail.
- **Actors:** Student, Partner
- **Data Requirements:** Job ID, application information, selected portfolio/project versions.
- **Validation / Preconditions:** Student eligible to apply to job; Partner owns/manages job and has permission to view application. Selected portfolio/project data must satisfy selection rules.
- **Processing and Expected Result:** Create application with relevant application-time snapshot so later edits do not alter the submitted record. Partner can view submitted project detail and available assessment information subject to authorization, including non-verified projects when included.
- **Exception Handling:** Reject invalid job or ineligible/duplicate application according to current job rules; deny unauthorized applicant data access.
- **Implementation Reference:** `POST /api/opportunities/{jobId}/applications; GET /api/partner/jobs/{jobId}/applications`

## H. Commission, wallet and withdrawals

### NEW (3.26.1) — Configure Verification Commission Rate

- **Function Trigger:** Open commission setting and save assessor percentage.
- **Actors:** Admin or Accountant with required finance permission
- **Data Requirements:** Assessor commission rate as an integer from 0 to 100.
- **Validation / Preconditions:** Authorized finance actor; valid percentage.
- **Processing and Expected Result:** Persist current commission configuration for future eligible checkout transactions. Calculate platform share as the remainder. Snapshot applied commission at payment checkout creation so subsequent configuration changes do not affect that transaction.
- **Exception Handling:** Reject invalid rate or unauthorized actor; retain existing configuration on failure.
- **Implementation Reference:** `GET/PUT /api/admin/finance/verification-commission`

### NEW (3.26.2) — Record Pending Assessor Income

- **Function Trigger:** Eligible student payment is accepted and assessor assigned.
- **Actors:** System; Assessor views own wallet
- **Data Requirements:** Accepted transaction, snapshot rate, verified expected fee and assignment.
- **Validation / Preconditions:** Valid payment tied to eligible assignment and snapshot commission configuration; no blocking refund/cancellation.
- **Processing and Expected Result:** Calculate assessor share = expected fee × applied percentage / 100, rounded to whole VND according to backend rule; platform share = expected fee − assessor share. Show assessor's relevant pending income before report finalization. Funds are not yet withdrawable or credited to available assessor balance. Example: 500,000 VND × 70% = 350,000 VND pending; 150,000 VND is platform share.
- **Exception Handling:** If cancellation or replacement occurs before qualifying report, do not credit cancelled assessor. Missing/incompatible payment snapshot requires controlled correction.
- **Implementation Reference:** `Payment/assignment services; GET /api/wallet`

### NEW (3.26.3) — Credit Assessor Wallet after Official Report

- **Function Trigger:** Assigned assessor successfully submits final report.
- **Actors:** System
- **Data Requirements:** Official report, assignment/verification ID and accepted payment with snapshot commission.
- **Validation / Preconditions:** Eligible current assignment and valid final report, whether Verified or Failed; accepted qualifying payment, no disqualifying refund and no existing credit for same settlement. Excess-only refund does not reduce the eligible expected assessment fee.
- **Processing and Expected Result:** Finalize report and credit recorded assessor commission once to wallet ledger using transaction-consistent settlement. Pending income is no longer pending for that assignment; amount becomes available according to wallet rules. Example: 350,000 VND is credited after final report, regardless of pass/fail. Later configuration changes do not affect settled share.
- **Exception Handling:** Reject unsafe or duplicate settlement; no credit for draft, cancelled or replaced assignment. Legacy payment without required snapshot needs reconciliation.
- **Implementation Reference:** `POST /api/reports; wallet/finance settlement service`

### NEW (3.26.4) — View Wallet and Income History

- **Function Trigger:** Open wallet or finance ledger.
- **Actors:** Assessor; other eligible wallet owners; authorized finance staff via admin
- **Data Requirements:** Authenticated owner, applicable filters/page.
- **Validation / Preconditions:** Wallet owner or appropriately authorized finance staff.
- **Processing and Expected Result:** Return ledger balance, reserved/withdrawal amounts, available balance and eligible pending income. Pending assessment income is separate from withdrawable balance; available balance accounts for reserved withdrawals.
- **Exception Handling:** Return empty history if no entries; deny access to another wallet without authority.
- **Implementation Reference:** `GET /api/wallet; GET /api/admin/finance/ledger`

### NEW (3.26.5) — Request or Cancel Wallet Withdrawal

- **Function Trigger:** Submit withdrawal request or cancel eligible request.
- **Actors:** Wallet Owner
- **Data Requirements:** Amount, destination information and withdrawal ID where cancelling.
- **Validation / Preconditions:** Owner's available balance sufficient; valid amount/payment destination; cancellation only in eligible state.
- **Processing and Expected Result:** Create withdrawal request and reserve corresponding available balance. Cancel eligible unused request and release reservation. Preserve transaction history.
- **Exception Handling:** Reject insufficient funds, invalid destination or non-cancellable state; prevent duplicate spend.
- **Implementation Reference:** `POST /api/wallet/withdrawals; POST /api/wallet/withdrawals/{id}/cancel`

### NEW (3.26.6) — Review and Settle Wallet Withdrawal

- **Function Trigger:** Review a withdrawal, create payment order, or confirm transfer.
- **Actors:** Admin, Accountant with applicable finance permission
- **Data Requirements:** Withdrawal ID, decision, payout/transfer evidence.
- **Validation / Preconditions:** Authorized staff; valid workflow transition and unique valid transfer evidence; reservation and ledger must remain consistent.
- **Processing and Expected Result:** Review request, progress approved payout through order and confirmation, or reject and release reservation according to status. Record actual payment with auditable ledger history.
- **Exception Handling:** Reject duplicate or invalid confirmation, unauthorized transition or conflicting evidence.
- **Implementation Reference:** `GET /api/admin/finance/withdrawals; POST .../{id}/review; POST .../{id}/order; POST .../{id}/confirm`

## I. Assessor profile and specialization administration

### NEW (3.27.1) — View and Update Assessor Profile

- **Function Trigger:** Open profile or assessor saves own profile.
- **Actors:** Assessor; authorized Student/Partner/Admin viewers
- **Data Requirements:** Profile ID; identity/contact fields, avatar/cover, job title, company, experience, education, links and specialization selection.
- **Validation / Preconditions:** Assessor edits own profile; validate data/assets; years of experience 0–80; active catalog specialization choices and pending commitment guards; public viewers receive permitted fields.
- **Processing and Expected Result:** Save professional data and selected expertise. Authorized visitors may open assessor profile from verified project/report with assessor public information. Private profile data follows access control.
- **Exception Handling:** Reject invalid profile or unauthorized edits.
- **Implementation Reference:** `GET /api/profile/public/{profileId}; GET /api/profile/assessor/{profileId}; PUT /api/profile/assessor`

### NEW (3.27.2) — Admin View Assessor List and Detail

- **Function Trigger:** Open dedicated assessor management list or select assessor.
- **Actors:** Admin
- **Data Requirements:** Profile/assessor ID, search/pagination where supported.
- **Validation / Preconditions:** Admin only; assessor is distinct from staff roles (Admin, Accountant, Verifier, Moderator).
- **Processing and Expected Result:** Return list and detail of assessor accounts with permitted profile and specialization information. Access assessment history/statistics via corresponding assignment endpoints; do not treat assessors as ordinary staff creation targets.
- **Exception Handling:** Return no matching records or not found; deny unauthorized actor.
- **Implementation Reference:** `GET /api/admin/assessors; GET /api/admin/assessors/{profileId}`

### NEW (3.27.3) — Manage Specialization Catalog

- **Function Trigger:** Add/edit specialization or view available choices.
- **Actors:** Admin; public/eligible users for active catalog reading
- **Data Requirements:** Specialization ID, name/status and applicable fields.
- **Validation / Preconditions:** Admin for mutation; valid specialization data. Deactivation disallowed if required by existing assessor/project assignment relationships.
- **Processing and Expected Result:** List active specializations for project/assessor selection; create or update catalog entries while respecting dependency checks.
- **Exception Handling:** Reject invalid data, duplicate or protected deactivation.
- **Implementation Reference:** `GET /api/specializations; GET/POST /api/admin/specializations; PUT /api/admin/specializations/{id}`


## J. Other affected account, notification and collaboration FRs

### 3.2 (existing FR) — Change Password

- **Function Trigger:** Submit change-password form.
- **Actors:** Authenticated User
- **Data Requirements:** Current password, new password, password confirmation.
- **Validation / Preconditions:** Valid session; current password matches; new password 8–1,024 characters, contains letter and digit; confirmation matches.
- **Processing and Expected Result:** Update password securely and apply the authentication service's session invalidation rules. Return successful result without exposing credentials.
- **Exception Handling:** Reject wrong current password, mismatched confirmation, invalid format or unauthorized user.
- **Implementation Reference:** `POST /api/auth/change-password`

### 3.2 (existing FR) — Request Password Reset

- **Function Trigger:** Submit forgot-password form.
- **Actors:** Unauthenticated User
- **Data Requirements:** Email address.
- **Validation / Preconditions:** Validate email format, enforce recovery request rate limits and use configured mail delivery/reset URL.
- **Processing and Expected Result:** If eligible account exists, initiate time-limited reset through email. Return generic accepted response so account existence is not disclosed. Email delivery depends on configured provider.
- **Exception Handling:** Reject malformed input/rate limit; service configuration or delivery failure may prevent recovery.
- **Implementation Reference:** `POST /api/auth/forgot-password`

### 3.2 (existing FR) — Reset Password

- **Function Trigger:** Submit new password through recovery flow.
- **Actors:** User with Password Reset Token
- **Data Requirements:** Reset token, new password and confirmation.
- **Validation / Preconditions:** Valid unexpired unconsumed token; password conforms to configured policy and confirmation matches.
- **Processing and Expected Result:** Replace credentials securely and apply token/session invalidation rules. A reset token cannot be repeatedly used.
- **Exception Handling:** Reject invalid, expired or consumed token or invalid password without updating account.
- **Implementation Reference:** `POST /api/auth/reset-password`

### 3.4 / 3.21 (affected FR) — Verify Account and Create Staff Account

- **Function Trigger:** Submit identity verification, approve assessor onboarding/contract, or create staff account.
- **Actors:** Student, Partner, Assessor, Admin, Verifier as applicable
- **Data Requirements:** Account/profile ID, verification evidence or contract/staff role data as appropriate.
- **Validation / Preconditions:** Student/Partner use manual verification; assessor verification follows approved contract/onboarding condition; staff creation only by authorized Admin for permitted staff roles.
- **Processing and Expected Result:** Record the appropriate verification outcome. Staff created by Admin are verified according to staff creation workflow; assessor does not repeat student/partner manual verification after eligible contract acceptance and is not a staff creation role.
- **Exception Handling:** Reject incomplete evidence/contract, invalid staff role or unauthorized actor; preserve status on failure.
- **Implementation Reference:** `StudentVerificationController; PartnerVerificationController; AssessorActivation/Contract controllers; POST /api/staff/accounts`

### 3.20 / 3.24 (affected FR) — View Verification Reminders and Background Processing

- **Function Trigger:** Open verification notifications or worker processes periodic tasks.
- **Actors:** Student, Assessor, Admin; System
- **Data Requirements:** Authenticated actor; eligible verification/assignment, booking/payment and time data.
- **Validation / Preconditions:** Only permitted relevant reminders; worker processes eligible records using configured rules and idempotency controls.
- **Processing and Expected Result:** Expose upcoming assessment and report-deadline reminders to the relevant actor; process expired holds, overdue reports and eligible assignment/recovery cases. Reminders do not themselves complete a meeting, payment or report.
- **Exception Handling:** Skip resolved records; retain pending/review status when prerequisites are absent; avoid duplicate actions.
- **Implementation Reference:** `GET /api/verification-notifications; verification background services`

### NEW (if missing) — Browse Friends and Friendship Requests

- **Function Trigger:** Open friends, people, received requests or sent requests.
- **Actors:** Student
- **Data Requirements:** Search and pagination; optional project context; target profile for relationship query.
- **Validation / Preconditions:** Active Student account; project-context invitee search requires appropriate creator access.
- **Processing and Expected Result:** Return eligible people, accepted friends and incoming/outgoing requests with relationship state. Use friendship state for direct project invitation eligibility.
- **Exception Handling:** Reject invalid query, unauthorized context or inactive account.
- **Implementation Reference:** `GET /api/friendships; GET .../people; GET .../requests/received; GET .../requests/sent; GET .../relationship/{profileId}`

### NEW (if missing) — Send and Resolve Friendship Request

- **Function Trigger:** Send request or accept, reject, cancel or remove relationship.
- **Actors:** Student
- **Data Requirements:** Receiver account ID or friendship ID and current relationship version for decision.
- **Validation / Preconditions:** Active Student; target eligible active Student; no self-request or existing accepted/pending duplicate. Recipient accepts/rejects, sender cancels, accepted parties may remove; version check prevents stale updates.
- **Processing and Expected Result:** Create pending request. Resolve accepted/rejected/cancelled state or remove accepted relationship as appropriate. Acceptance establishes friendship and ensures direct conversation availability. Preserve consistency if two decisions race.
- **Exception Handling:** Reject duplicate, stale version, inactive account, unauthorized action or invalid state.
- **Implementation Reference:** `POST /api/friendships/requests; POST /api/friendships/{id}/accept, /reject or /cancel; DELETE /api/friendships/{id}`

### 3.8 / NEW (if missing) — View Messaging Conversations and History

- **Function Trigger:** Open conversation list, direct conversation, group or linked project chat.
- **Actors:** Authenticated eligible User
- **Data Requirements:** Conversation ID, peer profile or project ID; search/filter and pagination.
- **Validation / Preconditions:** Actor must have conversation membership/eligible direct-chat access and satisfy project-specific access checks.
- **Processing and Expected Result:** Return authorized conversation summary, messages, participants and unread state. Friends, non-friends and group conversations are distinguished where supported. Linked project chat is resolved according to project access.
- **Exception Handling:** Reject unauthorized access and invalid IDs; return empty history when appropriate.
- **Implementation Reference:** `GET /api/messaging/conversations; GET .../conversations/{id}/messages; GET .../direct/{profileId}; GET .../projects/{id}/chat`

### 3.8 / NEW (if missing) — Send and Maintain Messages

- **Function Trigger:** Send message or perform supported message action.
- **Actors:** Authorized Conversation Participant
- **Data Requirements:** Conversation or recipient ID; client message ID, text, reply reference, attachments; message ID for edit/delete/reaction.
- **Validation / Preconditions:** Membership or direct-message eligibility; blocking, valid content, ownership/role and upload/rate limits apply. Edit/delete requires authorization for target message.
- **Processing and Expected Result:** Persist eligible message, optionally with reply and attachments; update unread state. Support authorized edit/delete/reaction and marking conversation read. Client message identifier supports duplicate protection.
- **Exception Handling:** Reject blocked, unauthorized, invalid or oversized requests; do not expose unrelated conversation contents.
- **Implementation Reference:** `POST /api/messaging/conversations/{id}/messages; POST .../direct/{profileId}/messages; PUT/DELETE .../messages/{id}; PUT .../messages/{id}/reaction; PUT .../conversations/{id}/read`

### NEW (if missing) — Manage Group Conversations and Messaging Preferences

- **Function Trigger:** Create/manage group or update personal conversation settings/block control.
- **Actors:** Authorized Conversation Participant or Group Manager
- **Data Requirements:** Group/conversation ID, members, role, settings or target account.
- **Validation / Preconditions:** Authenticated; group membership and appropriate management role; blocked or ineligible actions and invalid group changes are disallowed.
- **Processing and Expected Result:** Create group, manage eligible member/role changes and personal settings as permitted. Support account blocking/unblocking for messaging access and protect existing conversation data.
- **Exception Handling:** Reject invalid membership/role, duplicate or unauthorized change.
- **Implementation Reference:** `POST /api/messaging/groups; PUT .../conversations/{id}/group; POST/DELETE .../conversations/{id}/members; PUT .../conversations/{id}/members/{accountId}/role; PUT .../conversations/{id}/settings; PUT/DELETE .../blocks/{accountId}`

## K. Final consistency checklist for the report editor

- Replace obsolete project pre-approval/rejection FRs with report handling. Do not describe Hidden as permanently uneditable: the creator can edit content and conditionally delete, members can read, and recruitment/verification/team mutations remain blocked. A project report does not by itself hide a project.
- Use the same project status names everywhere: Active, Completed, Hidden (Pending may be present in legacy data); verification statuses Pending, Verified, Failed, Cancelled. Do not use InsufficientEvidence or Rejected as current project/verification state values.
- Distinguish completed project, verified project, completed assessment assignment, successful payment and available wallet balance. They are not equivalent.
- Link the relevant revised BR identifiers to each FR's validation and processing blocks. The new BR and FE numbering was not supplied; do not assume the old IDs still match. If the report format includes an explicit Business Rules row, add the updated IDs there; the rule wording is already included in the FR text.
- Keep date/time and booking settings consistent with the deployed configuration, especially Vietnam local time, hold duration, report deadline and retry windows. The figures in this file describe the inspected local backend configuration/workflow.
- Verify that the revised frontend supports the backend rules, including creator-only Hidden editing/deletion controls, non-verified CV selection, version-specific display, payment renewal and assessor statistics. This file does not certify deployed UI behavior.
- Do not claim a requirement is implemented merely because an API route exists; UI and end-to-end acceptance testing are separate activities. No source code changes are performed by this document.
- Keep unaffected FRs (ordinary login/registration, job CRUD, community posting, ads, packages, skills, notifications and staff administration unrelated to the revisions) in the existing report unless your updated feature/BR list changed them. This document is a replacement/addition set, not a rewrite of every unchanged FR in the original report.


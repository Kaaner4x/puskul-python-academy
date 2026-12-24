/**
 * RhythmCode (Püskül) - Student Session Sync & Live Telemetry Client
 * Synchronizes server-side classroom progress + teacher chapter pacing locks,
 * and sends non-blocking telemetry events (attempts, errors, hints, completions).
 */
(function () {
    const PENDING_QUEUE_KEY = 'puskul_pending_completions_v1';

    const StudentTelemetry = {
        activeState: null,

        _readPendingQueue() {
            try {
                const raw = localStorage.getItem(PENDING_QUEUE_KEY);
                const parsed = raw ? JSON.parse(raw) : [];
                return Array.isArray(parsed) ? parsed : [];
            } catch {
                return [];
            }
        },

        _writePendingQueue(items) {
            try {
                if (!items.length) localStorage.removeItem(PENDING_QUEUE_KEY);
                else localStorage.setItem(PENDING_QUEUE_KEY, JSON.stringify(items.slice(-20)));
            } catch { /* ignore quota errors */ }
        },

        _enqueueCompletion(payload) {
            const queue = this._readPendingQueue();
            if (!queue.some((q) => q.taskId === payload.taskId)) {
                queue.push(payload);
                this._writePendingQueue(queue);
            }
        },

        async flushPendingCompletions() {
            const queue = this._readPendingQueue();
            if (!queue.length) return;
            const remaining = [];
            for (const item of queue) {
                const ok = await this._postTelemetry(item);
                if (!ok) remaining.push(item);
            }
            this._writePendingQueue(remaining);
        },

        async _postTelemetry(payload) {
            try {
                const res = await fetch('/api/telemetry/event', {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify(payload)
                });
                return Boolean(res && res.ok);
            } catch {
                return false;
            }
        },

        async syncState() {
            await this.flushPendingCompletions();
            try {
                const res = await fetch('/api/student/state', { credentials: 'same-origin' });
                if (!res.ok) return null;
                const data = await res.json();
                if (!data || !data.active) {
                    if (window.AcademyProgress) window.AcademyProgress.setClassroomPacing(3);
                    window.dispatchEvent(new CustomEvent('puskul:student-state-synced', { detail: null }));
                    return null;
                }
                this.activeState = data;
                if (window.AcademyProgress) {
                    window.AcademyProgress.setClassroomPacing(data.maxUnlockedChapter || 3);
                    if (Array.isArray(data.completedTaskIds)) {
                        window.AcademyProgress.syncCompletedFromServer(data.completedTaskIds);
                    }
                }
                window.dispatchEvent(new CustomEvent('puskul:student-state-synced', { detail: data }));
                this.renderClassroomBanner(data);
                return data;
            } catch {
                return null;
            }
        },

        renderClassroomBanner(data) {
            const slot = document.getElementById('classroomBannerSlot');
            if (!slot || !data) return;

            const hasAnnouncement = data.announcementText && data.announcementText.trim().length > 0;
            const hasTarget = data.targetEndTask && data.targetEndTask >= (data.targetStartTask || 1);
            const completedCount = Array.isArray(data.completedTaskIds) ? data.completedTaskIds.length : 0;

            slot.textContent = '';
            const bar = document.createElement('div');
            bar.className = 'classroom-announcement-bar';

            const textWrap = document.createElement('div');
            textWrap.className = 'classroom-announcement-items';

            const classPill = document.createElement('a');
            classPill.href = '/Katil';
            classPill.title = 'Sınıf bilgileri';
            classPill.className = 'classroom-pill-primary';
            const totalTasks = data.totalTasks || 6;
            classPill.textContent = `🎒 ${data.fullName || 'Katılımcı'} (${data.gradeSection || ''})`;
            textWrap.appendChild(classPill);

            const progressPill = document.createElement('span');
            progressPill.className = 'classroom-pill-progress';
            progressPill.textContent = `⭐ ${completedCount} / ${totalTasks}`;
            textWrap.appendChild(progressPill);

            if (hasTarget) {
                const badge = document.createElement('span');
                badge.className = 'classroom-pill-target';
                let targetLabel = `🎯 Görev ${data.targetStartTask}–${data.targetEndTask}`;
                if (data.targetDueDateUtc) {
                    const d = new Date(data.targetDueDateUtc);
                    if (!isNaN(d.getTime())) {
                        targetLabel += ` (${d.toLocaleDateString('tr-TR')})`;
                    }
                }
                badge.textContent = targetLabel;
                textWrap.appendChild(badge);
            }

            if (hasAnnouncement) {
                const ann = document.createElement('span');
                const strong = document.createElement('strong');
                strong.textContent = '📢 ';
                ann.appendChild(strong);
                ann.appendChild(document.createTextNode(data.announcementText));
                textWrap.appendChild(ann);
            }

            const closeBtn = document.createElement('button');
            closeBtn.type = 'button';
            closeBtn.className = 'classroom-banner-close';
            closeBtn.textContent = '✕';
            closeBtn.setAttribute('aria-label', 'Ders özetini gizle');
            closeBtn.addEventListener('click', () => slot.classList.add('d-none'));

            bar.appendChild(textWrap);
            bar.appendChild(closeBtn);
            slot.appendChild(bar);
            slot.classList.remove('d-none');
        },

        sendEvent(taskId, eventType, elapsedSeconds = 0) {
            const payload = {
                taskId: parseInt(taskId, 10),
                eventType: String(eventType || 'attempt'),
                elapsedSeconds: Math.max(0, Math.round(elapsedSeconds || 0))
            };
            const isComplete = payload.eventType === 'complete';

            return this._postTelemetry(payload).then((ok) => {
                if (ok || !isComplete) return ok;
                return new Promise((resolve) => {
                    setTimeout(() => {
                        this._postTelemetry(payload).then((retryOk) => {
                            if (!retryOk) this._enqueueCompletion(payload);
                            resolve(retryOk);
                        });
                    }, 1500);
                });
            });
        }
    };

    window.StudentTelemetry = StudentTelemetry;

    window.addEventListener('online', () => {
        StudentTelemetry.flushPendingCompletions();
    });

    document.addEventListener('DOMContentLoaded', () => {
        StudentTelemetry.syncState();
    });
})();

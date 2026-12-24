/**
 * RhythmCode - Progress & Local State Manager (SOLID / SRP)
 * Persists completed tasks, chapter celebrations, and configurable unlock mode in localStorage.
 */
class ProgressManager {
    static STORAGE_KEY = 'puskul_progress_v1';
    static LEGACY_SESSION_KEY = 'puskul_session_progress';
    static UNLOCK_ALL_KEY = 'puskul_unlock_all';
    static SCHEMA_VERSION = 1;

    static _readRawStorage() {
        try {
            if (typeof localStorage !== 'undefined') {
                const localRaw = localStorage.getItem(ProgressManager.STORAGE_KEY);
                if (localRaw) return localRaw;
            }
            if (typeof sessionStorage !== 'undefined') {
                const legacyRaw = sessionStorage.getItem(ProgressManager.LEGACY_SESSION_KEY);
                if (legacyRaw) {
                    if (typeof localStorage !== 'undefined') {
                        localStorage.setItem(ProgressManager.STORAGE_KEY, legacyRaw);
                    }
                    return legacyRaw;
                }
            }
        } catch {
            return null;
        }
        return null;
    }

    static _writeProgress(progress) {
        const payload = {
            schemaVersion: ProgressManager.SCHEMA_VERSION,
            completed: progress.completed,
            celebrated: progress.celebrated
        };
        try {
            if (typeof localStorage !== 'undefined') {
                localStorage.setItem(ProgressManager.STORAGE_KEY, JSON.stringify(payload));
            }
        } catch (err) {
            console.warn('LocalStorage write error:', err);
        }
    }

    /**
     * Get the current progress state
     * @returns {{ schemaVersion: number, completed: number[], celebrated: number[] }}
     */
    static getProgress() {
        try {
            const raw = ProgressManager._readRawStorage();
            if (!raw) {
                return { schemaVersion: ProgressManager.SCHEMA_VERSION, completed: [], celebrated: [] };
            }
            const data = JSON.parse(raw);
            if (!data || typeof data !== 'object') {
                return { schemaVersion: ProgressManager.SCHEMA_VERSION, completed: [], celebrated: [] };
            }
            const completed = Array.isArray(data.completed)
                ? data.completed.filter(n => Number.isInteger(n) && n > 0)
                : [];
            const celebrated = Array.isArray(data.celebrated)
                ? data.celebrated.filter(n => Number.isInteger(n) && n > 0)
                : [];
            return { schemaVersion: ProgressManager.SCHEMA_VERSION, completed, celebrated };
        } catch {
            return { schemaVersion: ProgressManager.SCHEMA_VERSION, completed: [], celebrated: [] };
        }
    }

    /**
     * Mark a task as completed
     * @param {number} taskId
     */
    static completeTask(taskId) {
        const id = parseInt(taskId, 10);
        if (isNaN(id) || id < 1) return;
        const progress = ProgressManager.getProgress();
        if (!progress.completed.includes(id)) {
            progress.completed.push(id);
            ProgressManager._writeProgress(progress);
        }
    }

    /**
     * Check if a task is marked completed
     * @param {number} taskId
     * @returns {boolean}
     */
    static isTaskCompleted(taskId) {
        const progress = ProgressManager.getProgress();
        return progress.completed.includes(taskId);
    }

    /**
     * Teacher / developer free-navigation toggle.
     * Automatically enabled when running in ASP.NET Core Development mode (data-dev-mode="true"),
     * unless explicitly disabled via localStorage.
     * @returns {boolean}
     */
    static isUnlockAllEnabled() {
        try {
            if (typeof localStorage !== 'undefined') {
                const stored = localStorage.getItem(ProgressManager.UNLOCK_ALL_KEY);
                if (stored === 'true') return true;
                if (stored === 'false') return false;
            }
            if (typeof document !== 'undefined' && document.body && document.body.dataset.devMode === 'true') {
                return true;
            }
            return false;
        } catch {
            return false;
        }
    }

    /**
     * Enable or disable free-navigation unlock mode
     * @param {boolean} enabled
     */
    static setUnlockAll(enabled) {
        try {
            if (typeof localStorage !== 'undefined') {
                if (enabled) {
                    localStorage.setItem(ProgressManager.UNLOCK_ALL_KEY, 'true');
                } else {
                    localStorage.removeItem(ProgressManager.UNLOCK_ALL_KEY);
                }
            }
        } catch {
            // ignore storage restrictions
        }
    }

    /**
     * Check if a task is unlocked sequentially (or via teacher/dev unlock-all flag)
     * @param {number} taskId
     * @returns {boolean}
     */
    static isTaskUnlocked(taskId) {
        const id = parseInt(taskId, 10);
        return !isNaN(id) && id >= 1;
    }

    static getChapterRange(chapterId) {
        return { startId: 1, endId: 10 };
    }

    /**
     * Finds the currently active task for a given chapter or entire adventure
     * @param {number} [chapterId] (0, 1, 2, 3, or 4)
     * @returns {number} taskId
     */
    static getActiveTaskForChapter(chapterId) {
        const { startId, endId } = ProgressManager.getChapterRange(chapterId);

        for (let id = startId; id <= endId; id++) {
            if (!ProgressManager.isTaskCompleted(id)) {
                return id;
            }
        }
        return endId;
    }

    /**
     * Check if all tasks in a chapter are completed
     * @param {number} chapterId (1, 2, 3, or 4)
     * @returns {boolean}
     */
    static isChapterCompleted(chapterId) {
        const { startId, endId } = ProgressManager.getChapterRange(chapterId);
        for (let id = startId; id <= endId; id++) {
            if (!ProgressManager.isTaskCompleted(id)) {
                return false;
            }
        }
        return true;
    }

    /**
     * Check if a chapter celebration has already been shown
     * @param {number} chapterId
     * @returns {boolean}
     */
    static hasCelebratedChapter(chapterId) {
        const progress = ProgressManager.getProgress();
        return Array.isArray(progress.celebrated) && progress.celebrated.includes(chapterId);
    }

    /**
     * Mark a chapter celebration as shown
     * @param {number} chapterId
     */
    static markChapterCelebrated(chapterId) {
        const progress = ProgressManager.getProgress();
        if (!Array.isArray(progress.celebrated)) {
            progress.celebrated = [];
        }
        if (!progress.celebrated.includes(chapterId)) {
            progress.celebrated.push(chapterId);
            ProgressManager._writeProgress(progress);
        }
    }

    /**
     * Reset progress (useful for clearing shared school computers)
     */
    static resetProgress() {
        try {
            if (typeof localStorage !== 'undefined') {
                localStorage.removeItem(ProgressManager.STORAGE_KEY);
                localStorage.removeItem(AcademyProgress.STORAGE_KEY);
            }
            if (typeof sessionStorage !== 'undefined') {
                sessionStorage.removeItem(ProgressManager.LEGACY_SESSION_KEY);
            }
        } catch {
            // ignore
        }
    }
}

class AcademyProgress {
    static STORAGE_KEY = 'puskul_python_academy_progress_v1';
    static PACING_KEY = 'puskul_classroom_max_chapter_v1';

    static setClassroomPacing(maxChapter) {
        try {
            const val = Math.max(1, Math.min(3, parseInt(maxChapter, 10) || 3));
            if (typeof sessionStorage !== 'undefined') {
                sessionStorage.setItem(AcademyProgress.PACING_KEY, String(val));
            }
        } catch {
            // ignore
        }
    }

    static getClassroomPacing() {
        try {
            if (typeof sessionStorage === 'undefined') return 3;
            const raw = sessionStorage.getItem(AcademyProgress.PACING_KEY);
            const parsed = parseInt(raw || '3', 10);
            return Number.isNaN(parsed) ? 3 : Math.max(1, Math.min(3, parsed));
        } catch {
            return 3;
        }
    }

    static syncCompletedFromServer(taskIds) {
        if (!Array.isArray(taskIds)) return;
        const normalized = Array.from(
            new Set(
                taskIds
                    .map((rawId) => parseInt(rawId, 10))
                    .filter((id) => !Number.isNaN(id) && id >= 1 && id <= 10)
            )
        ).sort((a, b) => a - b);

        const progress = AcademyProgress.getProgress();
        const same =
            progress.completed.length === normalized.length &&
            progress.completed.every((val, idx) => val === normalized[idx]);

        if (!same) {
            progress.completed = normalized;
            AcademyProgress._write(progress);
        }
    }

    static getProgress() {
        try {
            if (typeof localStorage === 'undefined') return { completed: [], celebrated: [] };
            const raw = localStorage.getItem(AcademyProgress.STORAGE_KEY);
            if (!raw) return { completed: [], celebrated: [] };
            const parsed = JSON.parse(raw);
            return {
                completed: Array.isArray(parsed.completed) ? parsed.completed : [],
                celebrated: Array.isArray(parsed.celebrated) ? parsed.celebrated : []
            };
        } catch {
            return { completed: [], celebrated: [] };
        }
    }

    static _write(data) {
        try {
            if (typeof localStorage !== 'undefined') {
                localStorage.setItem(AcademyProgress.STORAGE_KEY, JSON.stringify(data));
            }
        } catch {
            // ignore
        }
    }

    static completeTask(taskId) {
        const id = parseInt(taskId, 10);
        if (isNaN(id) || id < 1 || id > 10) return;
        const progress = AcademyProgress.getProgress();
        if (!progress.completed.includes(id)) {
            progress.completed.push(id);
            progress.completed.sort((a, b) => a - b);
            AcademyProgress._write(progress);
        }
    }

    static isTaskCompleted(taskId) {
        const id = parseInt(taskId, 10);
        return AcademyProgress.getProgress().completed.includes(id);
    }

    static isTaskUnlocked(taskId) {
        const id = parseInt(taskId, 10);
        return !isNaN(id) && id >= 1 && id <= 10;
    }

    static getChapterRange(chapterId) {
        return { startId: 1, endId: 10 };
    }

    static getActiveTaskForChapter(chapterId) {
        const { startId, endId } = AcademyProgress.getChapterRange(chapterId);
        for (let id = startId; id <= endId; id++) {
            if (!AcademyProgress.isTaskCompleted(id)) return id;
        }
        return endId;
    }

    static isChapterCompleted(chapterId) {
        const { startId, endId } = AcademyProgress.getChapterRange(chapterId);
        for (let id = startId; id <= endId; id++) {
            if (!AcademyProgress.isTaskCompleted(id)) return false;
        }
        return true;
    }

    static hasCelebratedChapter(chapterId) {
        return AcademyProgress.getProgress().celebrated.includes(chapterId);
    }

    static markChapterCelebrated(chapterId) {
        const progress = AcademyProgress.getProgress();
        if (!progress.celebrated.includes(chapterId)) {
            progress.celebrated.push(chapterId);
            AcademyProgress._write(progress);
        }
    }
}

if (typeof window !== 'undefined') {
    window.ProgressManager = ProgressManager;
    window.AcademyProgress = AcademyProgress;
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = { ProgressManager, AcademyProgress };
}

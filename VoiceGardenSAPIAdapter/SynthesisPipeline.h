// SynthesisPipeline.h: the parts of speaking an utterance to SAPI that do not
// need the engine — cutting the text into sentences, and putting audio and
// events in order. Header-only; used by TTSEngine.cpp.
//
// Why an utterance is spoken a sentence at a time. SAPI holds an engine's
// Write once half a second of audio is queued (the audio object's default
// buffer, see ISpAudio::GetBufferInfo). An engine that wrote to the site from
// the thread it synthesises on can therefore never work ahead of the speaker.
// With a model that makes a whole request before any of it exists, or a cloud
// request that returns a whole waveform, the first sound then waits for the
// whole utterance, and nothing shortens the wait but shorter text.
//
// So the text is cut into sentences and synthesised on a thread of its own;
// what each sentence produces goes into a queue; SAPI's thread takes from the
// queue and writes to the site. The worker stays ahead of the speaker by up to
// a bounded amount, so a sentence is made while the previous one plays.

#pragma once

#include <windows.h>
#include <sapi.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstddef>
#include <cstdint>
#include <deque>
#include <mutex>
#include <string>
#include <vector>

namespace SynthesisPipeline
{
	// A piece is one sentence. Very short sentences are grouped until they
	// amount to something (kMinPieceChars); a sentence longer than a full
	// piece (kMaxPieceChars) is cut, after a word.
	//
	// Why a sentence. The runtime times a word by laying a batch's words over
	// the batch's audio at one assumed speaking rate. An engine that makes a
	// whole request in one go (Kokoro, Phonon, a cloud request that returns a
	// waveform) has a batch per request, and voices do not keep one rate from
	// sentence to sentence: over three sentences the words of the last were
	// handed over seconds late. One sentence a batch keeps each sentence's
	// words on its own audio. It also means the first sound waits for one
	// sentence, not for a piece of several.
	constexpr size_t kMinPieceChars = 80;
	constexpr size_t kMaxPieceChars = 400;

	// Audio kept ready before the first write: the cushion the speaker has
	// when the next piece takes longer than its predecessor took to make.
	constexpr double kPrebufferSeconds = 1.0;
	// The most the worker runs ahead of the speaker.
	constexpr double kMaxLeadSeconds = 15.0;

	// ------------------------------------------------------------------
	// Text
	// ------------------------------------------------------------------

	inline bool IsClosingPunct(wchar_t c)
	{
		return c == L'"' || c == L'\'' || c == L')' || c == L']' || c == L'}'
			|| c == L'\u201D' || c == L'\u2019'   // ” ’
			|| c == L'\u300D' || c == L'\u300F'   // 」 』
			|| c == L'\u300B';                    // 》
	}

	inline bool IsSpace(wchar_t c) { return c == L' ' || c == L'\t' || c == L'\r' || c == L'\n'; }

	// Whether the word ending just before a full stop at `dot` is one that
	// does not end a sentence: "Mr", "e.g", a month, an initial.
	inline bool IsAbbreviationBefore(std::wstring_view text, size_t dot)
	{
		size_t begin = dot;
		while (begin > 0 && !IsSpace(text[begin - 1]))
			--begin;
		const std::wstring_view word = text.substr(begin, dot - begin);
		if (word.empty())
			return false;

		wchar_t lowered[12] = {};
		if (word.size() < _countof(lowered))
		{
			for (size_t i = 0; i < word.size(); ++i)
				lowered[i] = static_cast<wchar_t>(towlower(word[i]));
			static constexpr const wchar_t* kAbbreviations[] = {
				L"mr", L"mrs", L"ms", L"dr", L"prof", L"sr", L"jr", L"st", L"mt", L"vs",
				L"etc", L"e.g", L"i.e", L"approx", L"apt", L"ave", L"blvd", L"rd", L"dept",
				L"est", L"fig", L"inc", L"ltd", L"co", L"corp", L"nos", L"pp", L"vol",
				L"al", L"ca", L"cf", L"seq", L"capt", L"gen", L"lt", L"sgt", L"hon",
				L"rev", L"sen", L"rep", L"a.m", L"p.m", L"u.s", L"u.k", L"e.u",
				L"jan", L"feb", L"mar", L"apr", L"jun", L"jul", L"aug", L"sep", L"sept",
				L"oct", L"nov", L"dec", L"mon", L"tue", L"tues", L"wed", L"thu", L"thurs",
				L"fri", L"sat", L"sun" };
			for (const wchar_t* a : kAbbreviations)
				if (wcscmp(a, lowered) == 0)
					return true;
		}

		// An initial: "J. K. Rowling" is one name, not three sentences.
		if (word.size() == 1 && iswalpha(word[0]))
		{
			size_t next = dot + 1;
			while (next < text.size() && IsSpace(text[next]))
				++next;
			if (next < text.size() && iswupper(text[next]))
				return true;
		}
		return false;
	}

	// Whether a sentence ends at `end` (the index just after its last
	// character, closing quotes and brackets included in the sentence).
	inline bool IsSentenceEnd(std::wstring_view text, size_t end)
	{
		if (end == 0 || end > text.size())
			return false;
		size_t j = end;
		while (j > 0 && IsClosingPunct(text[j - 1]))
			--j;
		if (j == 0)
			return false;
		const wchar_t c = text[j - 1];
		if (c == L'\n' || c == L'\r')
			return true;
		if (c == L'\u3002' || c == L'\uFF01' || c == L'\uFF1F' || c == L'\u2026')   // 。 ！ ？ …
			return true;   // scripts without spaces between words
		if (c != L'.' && c != L'!' && c != L'?' && c != L';' && c != L':')
			return false;
		if (c == L'.')
		{
			// A dot between digits is a decimal point.
			if (j >= 2 && iswdigit(text[j - 2]) && end < text.size() && iswdigit(text[end]))
				return false;
			if (IsAbbreviationBefore(text, j - 1))
				return false;
		}
		return end == text.size() || IsSpace(text[end]);
	}

	// Where the sentence that starts at `start` ends: the first sentence end
	// within a full piece or, for a longer sentence, a cut after a word.
	inline size_t SentenceEnd(std::wstring_view text, size_t start)
	{
		const size_t size = text.size();
		const size_t pieceEnd = (std::min)(start + kMaxPieceChars, size);
		for (size_t i = start + 1; i <= pieceEnd; ++i)
			if (IsSentenceEnd(text, i))
				return i;
		for (size_t i = pieceEnd; i > start + 1; --i)
			if (IsSpace(text[i - 1]))
				return i;
		return pieceEnd;
	}

	// The piece that starts at `start`: its first sentence, and the short
	// sentences after it while the piece is still under kMinPieceChars, so
	// that "Yes. No. Maybe." is not three pieces of next to nothing.
	inline size_t FindPieceEnd(std::wstring_view text, size_t start)
	{
		size_t end = SentenceEnd(text, start);
		while (end < text.size() && end - start < kMinPieceChars)
		{
			const size_t next = SentenceEnd(text, end);
			if (next > start + kMaxPieceChars)
				break;
			end = next;
		}
		return end;
	}

	// ------------------------------------------------------------------
	// Audio and events, in order
	// ------------------------------------------------------------------

	// What goes to SAPI's thread: the events to add, then the audio to write.
	struct QueueItem
	{
		std::vector<uint8_t> audio;
		std::vector<SPEVENT> events;
		bool last = false;   // nothing follows in this utterance
	};

	// Collects what one piece of text produces and releases it in the order
	// SAPI must see it.
	//
	// Word events are placed against the audio rather than against the time
	// the runtime estimates for the word. That estimate assumes 150 words a
	// minute, and a voice that speaks faster runs past the end of its own
	// audio: the last words of an utterance would all be highlighted at the
	// end. The runtime fires an estimated boundary just before the audio of
	// its word is handed over, so the place for it is the audio handed over so
	// far. A boundary with a provider's own measurement is placed at the time
	// it reports.
	class PieceAssembler
	{
	public:
		void AddAudio(const uint8_t* data, size_t len)
		{
			m_audio.insert(m_audio.end(), data, data + len);
		}

		void AddEvent(const SPEVENT& spevent, float startS, bool estimated)
		{
			m_events.push_back(PendingEvent{ spevent, startS, estimated, m_audio.size(), 0, false });
		}

		// Audio of the piece received so far.
		size_t Bytes() const { return m_audio.size(); }

		// Audio of the piece not released yet.
		size_t HeldBytes() const { return m_audio.size() - m_emitted; }

		// Estimated events of the finished piece that came only after all its
		// audio had been handed over (set by Release with `complete`).
		size_t LateEvents() const { return m_lateEvents; }
		// Events of the piece so far.
		size_t Events() const { return m_events.size() + m_placed; }

		// Items for the audio up to `upTo` bytes of the piece (all of it by
		// default), each event in its place. `utteranceOffset` is the place of
		// the piece's unreleased audio in the utterance. With `complete`, the
		// piece is finished: events that came with its last audio, or after
		// it, are placed by the time they report when that lies within the
		// audio. An event whose audio has already been released goes out as
		// soon as may be.
		std::vector<QueueItem> Release(ULONGLONG utteranceOffset, double bytesPerSecond,
			bool complete, size_t upTo = static_cast<size_t>(-1))
		{
			const size_t base = m_emitted;   // audio of the piece already released
			const size_t total = m_audio.size();
			const size_t limit = complete ? total : (std::min)(upTo, total);
			std::vector<PendingEvent*> ready;
			for (auto& e : m_events)
			{
				if (e.placed)
					continue;
				const ULONGLONG reported = e.startS > 0.0f
					? static_cast<ULONGLONG>(static_cast<double>(e.startS) * bytesPerSecond + 0.5) : 0;
				ULONGLONG where = 0;   // bytes into the piece's audio
				if (e.estimated)
				{
					if (complete && e.arrivedAfterBytes >= total)
					{
						where = (std::min)(reported, static_cast<ULONGLONG>(total));
						++m_lateEvents;
					}
					else if (e.arrivedAfterBytes <= limit)
						where = e.arrivedAfterBytes;
					else
						continue;
				}
				else
				{
					if (e.startS < 0.0f)
						continue;   // a measurement without a time is no measurement
					if (reported > limit)
						continue;   // not reached yet
					where = reported;
				}
				e.where = (std::max)(where, static_cast<ULONGLONG>(base));
				e.placed = true;
				ready.push_back(&e);
			}
			std::stable_sort(ready.begin(), ready.end(),
				[](const PendingEvent* a, const PendingEvent* b) { return a->where < b->where; });

			std::vector<QueueItem> items;
			size_t audioAt = base;
			std::vector<SPEVENT> due;
			const auto flushAudio = [&](size_t to) {
				if (to <= audioAt && due.empty())
					return;
				QueueItem item;
				item.events = std::move(due);
				due.clear();
				item.audio.assign(m_audio.begin() + audioAt, m_audio.begin() + to);
				audioAt = to;
				items.push_back(std::move(item));
			};
			for (PendingEvent* e : ready)
			{
				if (e->where > audioAt)
					flushAudio(static_cast<size_t>((std::min)(e->where, static_cast<ULONGLONG>(limit))));
				SPEVENT ev = e->event;
				ev.ullAudioStreamOffset = utteranceOffset + (e->where - base);
				due.push_back(ev);
			}
			flushAudio(limit);

			m_events.erase(std::remove_if(m_events.begin(), m_events.end(),
				[](const PendingEvent& e) { return e.placed; }), m_events.end());
			m_placed += ready.size();
			m_emitted = complete ? 0 : limit;
			if (complete)
				m_audio = std::vector<uint8_t>();   // the piece is done; its audio is in the items
			return items;
		}

	private:
		struct PendingEvent
		{
			SPEVENT event;              // as it will go to SAPI, except ullAudioStreamOffset
			float startS;               // seconds into the piece, as the runtime reported
			bool estimated;             // the runtime's estimate, not a provider's measurement
			size_t arrivedAfterBytes;   // audio of the piece received before it arrived
			ULONGLONG where;            // bytes into the piece's audio, once placed
			bool placed;
		};

		std::vector<uint8_t> m_audio;
		std::vector<PendingEvent> m_events;
		size_t m_emitted = 0;
		size_t m_placed = 0;        // events already released
		size_t m_lateEvents = 0;    // of the estimated ones, those that came after all the audio
	};

	// Between the worker and SAPI's thread. Bounded by the audio it holds: the
	// worker waits while the queue is full, so it never runs further than
	// maxAudio ahead of the speaker.
	class Queue
	{
	public:
		enum class Pop { Item, Closed, Timeout };
		enum class Wait { Ready, Closed, Timeout };

		// Producer. False, and the item dropped, once `cancelled` is set.
		bool Push(QueueItem&& item, size_t maxAudio, const std::atomic_bool& cancelled)
		{
			std::unique_lock<std::mutex> lock(m_mutex);
			m_room.wait(lock, [&] { return cancelled.load(std::memory_order_acquire) || m_audio < maxAudio; });
			if (cancelled.load(std::memory_order_acquire))
				return false;
			m_audio += item.audio.size();
			m_items.push_back(std::move(item));
			m_item.notify_all();
			return true;
		}

		// Producer: nothing more will come.
		void Close()
		{
			std::lock_guard<std::mutex> lock(m_mutex);
			m_closed = true;
			m_item.notify_all();
			m_room.notify_all();
		}

		// Consumer.
		Pop WaitAndPop(QueueItem& out, DWORD timeoutMs)
		{
			std::unique_lock<std::mutex> lock(m_mutex);
			m_item.wait_for(lock, std::chrono::milliseconds(timeoutMs), [&] { return !m_items.empty() || m_closed; });
			if (m_items.empty())
				return m_closed ? Pop::Closed : Pop::Timeout;
			out = std::move(m_items.front());
			m_items.pop_front();
			m_audio -= out.audio.size();
			m_room.notify_all();
			return Pop::Item;
		}

		// Consumer: until at least `minBytes` of audio are queued, or the
		// worker is done — which is so once it has closed the queue, whether or
		// not its last item has been taken. An utterance shorter than the
		// cushion waited for must not wait for ever.
		Wait WaitForAudio(size_t minBytes, DWORD timeoutMs)
		{
			std::unique_lock<std::mutex> lock(m_mutex);
			const auto ready = [&] { return m_audio >= minBytes || m_closed; };
			if (!ready())
				m_item.wait_for(lock, std::chrono::milliseconds(timeoutMs), ready);
			if (m_audio >= minBytes)
				return Wait::Ready;
			return m_closed ? Wait::Closed : Wait::Timeout;
		}

		// Consumer: wake a worker waiting for room (after setting `cancelled`).
		void Wake()
		{
			std::lock_guard<std::mutex> lock(m_mutex);
			m_room.notify_all();
			m_item.notify_all();
		}

		void Clear()
		{
			std::lock_guard<std::mutex> lock(m_mutex);
			m_items.clear();
			m_audio = 0;
			m_closed = false;
			m_room.notify_all();
		}
	private:
		std::mutex m_mutex;
		std::condition_variable m_room;   // the worker waits here while the queue is full
		std::condition_variable m_item;   // SAPI's thread waits here for what comes next
		std::deque<QueueItem> m_items;
		size_t m_audio = 0;               // audio queued and not yet taken
		bool m_closed = false;
	};
} // namespace SynthesisPipeline

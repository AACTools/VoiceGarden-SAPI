// Tests for SynthesisPipeline.h: cutting text, sizing pieces, and ordering
// audio with events. No engine and no SAPI: built and run on its own by
// scripts\test-synthesis-pipeline.ps1.
//
// Each check prints one line when it fails; the exit code is the number of
// failures.

#include "../SynthesisPipeline.h"

#include <cstdio>
#include <string>
#include <thread>

namespace
{
	int g_failures = 0;

	void Check(bool ok, const char* what, const std::string& detail = {})
	{
		if (ok)
			return;
		++g_failures;
		if (detail.empty())
			std::printf("FAIL  %s\n", what);
		else
			std::printf("FAIL  %s  [%s]\n", what, detail.c_str());
	}

	std::string Quoted(std::wstring_view text, size_t start, size_t end)
	{
		std::string out = "\"";
		for (const wchar_t c : text.substr(start, end - start))
			out += c < 128 ? static_cast<char>(c) : '?';
		return out + "\"";
	}

	// The ends of the pieces of `text`, as the adapter walks them: past the
	// space after a sentence, then to the end of the piece.
	std::vector<size_t> PieceEnds(std::wstring_view text)
	{
		std::vector<size_t> ends;
		for (size_t at = 0; at < text.size();)
		{
			while (at < text.size() && SynthesisPipeline::IsSpace(text[at]))
				++at;
			if (at >= text.size())
				break;
			const size_t end = SynthesisPipeline::FindPieceEnd(text, at);
			if (end <= at)
				break;
			ends.push_back(end);
			at = end;
		}
		return ends;
	}

	void TestSentenceEnds()
	{
		using SynthesisPipeline::IsSentenceEnd;
		const std::wstring_view decimals = L"It costs 1.5 coins.";
		Check(!IsSentenceEnd(decimals, 10), "a dot between digits is a decimal point", "1.");
		Check(IsSentenceEnd(decimals, decimals.size()), "a full stop at the end ends the sentence");
		const std::wstring_view quoted = L"He said \"Go now.\" And left.";   // the closing quote is at 16
		Check(!IsSentenceEnd(quoted, 16), "no sentence end before the closing quote", "now.\"");
		Check(IsSentenceEnd(quoted, 17), "the sentence ends after its closing quote");
		const std::wstring_view mr = L"Mr. Smith arrived late. The train was gone.";   // the second full stop is at 22
		Check(!IsSentenceEnd(mr, 3), "an abbreviation does not end a sentence", "Mr.");
		Check(IsSentenceEnd(mr, 23), "the sentence ends at its full stop");
		const std::wstring_view initials = L"J. K. Rowling wrote it. Another one.";
		Check(!IsSentenceEnd(initials, 2) && !IsSentenceEnd(initials, 5), "initials do not end sentences", "J. K.");
		const std::wstring_view url = L"See example.com for more. Then go.";
		Check(!IsSentenceEnd(url, 15), "a dot inside a word is not a sentence end", "example.com");
		const std::wstring_view cjk = L"\u4F60\u597D\u3002\u4F60\u597D\u5417\uFF1F";   // 你好。你好吗？
		Check(IsSentenceEnd(cjk, 3) && IsSentenceEnd(cjk, cjk.size()), "CJK full stops end sentences without a space after them");
		const std::wstring_view line = L"First line\nsecond: third";
		Check(IsSentenceEnd(line, 11) && IsSentenceEnd(line, 18), "a line break and a colon end a sentence");
		Check(!IsSentenceEnd(line, 0) && !IsSentenceEnd(line, line.size() + 1), "no sentence ends before the text or after it");
	}

	void TestPieces()
	{
		using SynthesisPipeline::FindPieceEnd;
		const std::wstring shortText = L"Hi.";
		Check(FindPieceEnd(shortText, 0) == 3, "a text that fits a piece is one piece");

		const std::wstring two = L"Hi. Two words here! More.";
		Check(FindPieceEnd(two, 0) == two.size(), "very short sentences go together", Quoted(two, 0, two.size()));

		std::wstring shortSentences;
		for (int i = 0; i < 30; ++i)
			shortSentences += L"Yes. No. Maybe. ";
		// "Yes. No. Maybe. " five times (75 characters), then "Yes. No. ": short
		// sentences go together until the piece has kMinPieceChars to it.
		Check(FindPieceEnd(shortSentences, 0) == 84, "short sentences go together until the piece has something to it", std::to_string(FindPieceEnd(shortSentences, 0)));

		const std::wstring longSentence = L"aaaa bbbb cccc dddd eeee.";
		Check(FindPieceEnd(longSentence, 0) == longSentence.size(), "a sentence is a piece");

		// A sentence longer than a full piece is cut, after a word, and each
		// further piece starts where the last ended until the rest of the
		// sentence fits one.
		std::wstring veryLong;
		while (veryLong.size() < 1000)
			veryLong += L"word ";
		veryLong.back() = L'.';
		Check(FindPieceEnd(veryLong, 0) == 400 && veryLong[399] == L' ', "a sentence longer than a full piece is cut after a word", std::to_string(FindPieceEnd(veryLong, 0)));
		Check(FindPieceEnd(veryLong, 400) == 800, "and the next piece starts where the last ended", std::to_string(FindPieceEnd(veryLong, 400)));

		const std::wstring noSpace = L"\u4F60\u597D\u4F60\u597D\u4F60\u597D\u4F60\u597D\u4F60\u597D";   // no spaces, no stops
		Check(FindPieceEnd(noSpace, 0) == noSpace.size(), "text with neither spaces nor stops is one piece while it fits one");

		// Every character spoken exactly once, in order, and no sentence cut.
		std::wstring longText;
		for (int i = 0; i < 60; ++i)
			longText += L"The garden had gone quiet by the time the last visitors left, and the only sound was water moving through the old stone channel. ";
		const std::vector<size_t> ends = PieceEnds(longText);
		const size_t spokenEnd = longText.find_last_not_of(L" \t\r\n") + 1;   // the text ends with a space
		Check(!ends.empty() && ends.back() == spokenEnd, "the pieces cover the text", std::to_string(ends.empty() ? 0 : ends.back()));
		size_t at = 0, biggest = 0;
		bool inOrder = true, onSentences = true;
		for (const size_t end : ends)
		{
			inOrder = inOrder && end > at;
			onSentences = onSentences && (end == longText.size() || SynthesisPipeline::IsSentenceEnd(longText, end));
			biggest = (std::max)(biggest, end - at);
			at = end;
		}
		Check(inOrder, "the pieces are in order without overlap");
		Check(onSentences, "every piece ends at a sentence end");
		Check(biggest <= SynthesisPipeline::kMaxPieceChars, "no piece is longer than a full piece", std::to_string(biggest));
		Check(ends.size() == 60, "a sentence that is something by itself is a piece by itself", std::to_string(ends.size()));
	}


	SPEVENT WordEvent(ULONG offset)
	{
		SPEVENT ev{};
		ev.eEventId = SPEI_WORD_BOUNDARY;
		ev.elParamType = SPET_LPARAM_IS_UNDEFINED;
		ev.lParam = offset;
		ev.wParam = 3;
		return ev;
	}

	std::string Describe(const std::vector<SynthesisPipeline::QueueItem>& items)
	{
		std::string out;
		for (const auto& item : items)
		{
			out += item.events.empty() ? "" : "[" + std::to_string(item.events.size()) + " events at "
				+ std::to_string(item.events.front().ullAudioStreamOffset) + "] ";
			out += item.audio.empty() ? "" : "<" + std::to_string(item.audio.size()) + " bytes> ";
		}
		return out;
	}

	void TestAssembler()
	{
		using SynthesisPipeline::PieceAssembler;
		const double bps = 48000;
		std::vector<uint8_t> chunk(48000, 1);

		{
			// An estimated word handed over before its audio: it goes at the
			// audio handed over so far, whatever time was estimated for it.
			PieceAssembler piece;
			piece.AddEvent(WordEvent(0), 7.5f, true);
			piece.AddAudio(chunk.data(), chunk.size());
			const auto items = piece.Release(1000, bps, true);
			Check(items.size() == 1 && items[0].events.size() == 1 && items[0].events[0].ullAudioStreamOffset == 1000
				&& items[0].audio.size() == 48000, "an estimated word comes before the audio handed over after it", Describe(items));
		}
		{
			// An estimated word that came with the end of the audio, with a
			// time that lies within it: the audio up to that time, then the
			// word with the rest.
			PieceAssembler piece;
			piece.AddAudio(chunk.data(), chunk.size());
			piece.AddEvent(WordEvent(0), 0.5f, true);
			const auto items = piece.Release(0, bps, true);
			Check(items.size() == 2 && items[0].events.empty() && items[0].audio.size() == 24000
				&& items[1].events.size() == 1 && items[1].events[0].ullAudioStreamOffset == 24000
				&& items[1].audio.size() == 24000,
				"an estimated word timed inside the audio goes at its time, after the audio before it", Describe(items));
		}
		{
			// The same, with a time past the end of the audio: at the end.
			PieceAssembler piece;
			piece.AddAudio(chunk.data(), chunk.size());
			piece.AddEvent(WordEvent(0), 60.0f, true);
			const auto items = piece.Release(0, bps, true);
			Check(items.size() == 2 && items[0].events.empty() && items[0].audio.size() == 48000
				&& items[1].events.size() == 1 && items[1].events[0].ullAudioStreamOffset == 48000 && items[1].audio.empty(),
				"a word timed past the audio goes after all of it", Describe(items));
		}
		{
			// A measured word goes at its time, and is held until the audio
			// reaches it.
			PieceAssembler piece;
			piece.AddEvent(WordEvent(0), 1.0f, false);
			piece.AddAudio(chunk.data(), chunk.size());
			const auto early = piece.Release(0, bps, false, 24000);
			Check(early.size() == 1 && early[0].events.empty() && early[0].audio.size() == 24000,
				"a measured word is not released before the audio that reaches it", Describe(early));
			const auto then = piece.Release(24000, bps, false, 48000);
			Check(then.size() == 2 && then[0].events.empty() && then[0].audio.size() == 24000
				&& then[1].events.size() == 1 && then[1].events[0].ullAudioStreamOffset == 48000 && then[1].audio.empty(),
				"and is released once the audio has reached it", Describe(then));
			piece.AddAudio(chunk.data(), chunk.size());
			const auto rest = piece.Release(48000, bps, true);
			Check(rest.size() == 1 && rest[0].events.empty() && rest[0].audio.size() == 48000, "then the rest of the audio", Describe(rest));
		}
		{
			// Words at one position go together, in the order they came; one
			// that comes with the end of the audio, timed inside it, goes at
			// its time.
			PieceAssembler piece;
			piece.AddEvent(WordEvent(0), 0.0f, true);
			piece.AddEvent(WordEvent(5), 0.0f, true);
			piece.AddAudio(chunk.data(), chunk.size());
			piece.AddEvent(WordEvent(9), 0.75f, true);
			const auto items = piece.Release(0, bps, true);
			Check(items.size() == 2 && items[0].events.size() == 2 && items[0].events[0].lParam == 0
				&& items[0].events[1].lParam == 5 && items[0].audio.size() == 36000
				&& items[1].events.size() == 1 && items[1].events[0].lParam == 9 && items[1].events[0].ullAudioStreamOffset == 36000
				&& items[1].audio.size() == 12000,
				"words at one position are added together, in the order they came", Describe(items));
		}
		{
			// A word that arrives after its audio has gone out is not lost: it
			// goes out at once, after what is already out.
			PieceAssembler piece;
			piece.AddAudio(chunk.data(), chunk.size());
			const auto first = piece.Release(0, bps, false, 48000);
			Check(first.size() == 1 && first[0].audio.size() == 48000, "audio released in part", Describe(first));
			piece.AddEvent(WordEvent(0), 0.25f, true);
			const auto rest = piece.Release(48000, bps, true);
			Check(rest.size() == 1 && rest[0].events.size() == 1 && rest[0].events[0].ullAudioStreamOffset == 48000,
				"a late word still goes to SAPI, after the audio that is out", Describe(rest));
		}
		{
			// A piece that streams out in parts, words arriving between the
			// parts: each word goes at the audio handed over when it arrived,
			// counted once, wherever the earlier parts had got to.
			PieceAssembler piece;
			piece.AddAudio(chunk.data(), chunk.size());
			const auto part1 = piece.Release(0, bps, false, 48000);
			piece.AddEvent(WordEvent(10), 30.0f, true);                 // arrived after 48000 bytes
			piece.AddAudio(chunk.data(), chunk.size());
			const auto part2 = piece.Release(48000, bps, false, 96000);
			Check(part1.size() == 1 && part1[0].audio.size() == 48000 && part2.size() == 1
				&& part2[0].events.size() == 1 && part2[0].events[0].ullAudioStreamOffset == 48000 && part2[0].audio.size() == 48000,
				"a word that arrived after the first part goes before the second", Describe(part1) + "| " + Describe(part2));
			piece.AddEvent(WordEvent(20), 30.0f, true);                 // arrived after 96000 bytes
			piece.AddEvent(WordEvent(30), 30.0f, true);                 // and another, straight after
			piece.AddAudio(chunk.data(), chunk.size());
			const auto part3 = piece.Release(96000, bps, true);
			Check(part3.size() == 1 && part3[0].events.size() == 2 && part3[0].events[0].ullAudioStreamOffset == 96000
				&& part3[0].events[1].ullAudioStreamOffset == 96000 && part3[0].audio.size() == 48000,
				"words that arrived after the second part go before the third", Describe(part3));
		}
		{
			// Offsets count from the start of the utterance, not of the piece.
			PieceAssembler piece;
			piece.AddAudio(chunk.data(), chunk.size());
			const auto items = piece.Release(96000, bps, true);
			Check(items.size() == 1 && items[0].audio.size() == 48000, "audio of a later piece", Describe(items));
			PieceAssembler next;
			next.AddEvent(WordEvent(0), 0.0f, true);
			next.AddAudio(chunk.data(), chunk.size());
			const auto withWord = next.Release(144000, bps, true);
			Check(withWord.size() == 1 && withWord[0].events.size() == 1 && withWord[0].events[0].ullAudioStreamOffset == 144000,
				"the word's place counts the audio of the whole utterance", Describe(withWord));
		}
		{
			// Nothing to say: nothing to release.
			PieceAssembler piece;
			Check(piece.Release(0, bps, true).empty(), "an empty piece releases nothing");
			Check(piece.Bytes() == 0 && piece.HeldBytes() == 0, "and holds nothing");
		}
		{
			// A voice that hands its word events over only once a sentence's
			// audio is complete is told apart from one in step: the events
			// that came after all the audio are counted, and only those.
			PieceAssembler late;
			late.AddAudio(chunk.data(), chunk.size());
			for (int i = 0; i < 3; ++i) late.AddEvent(WordEvent(0), 0.5f * i, true);
			const auto items = late.Release(0, bps, true);
			Check(items.size() == 3 && items[0].events.size() == 1 && items[0].audio.size() == 24000
				&& items[1].events.size() == 1 && items[1].audio.size() == 24000
				&& items[2].events.size() == 1 && items[2].audio.empty()
				&& late.LateEvents() == 3 && late.Events() == 3, "three events after all the audio: three late, of three, placed by the times they report", Describe(items));
			PieceAssembler inStep;
			inStep.AddEvent(WordEvent(0), 0.0f, true);
			inStep.AddAudio(chunk.data(), chunk.size());
			inStep.AddEvent(WordEvent(5), 1.0f, true);
			const auto ok = inStep.Release(0, bps, true);
			Check(ok.size() == 2 && ok[0].events.size() == 1 && ok[0].audio.size() == 48000 && ok[1].events.size() == 1
				&& inStep.LateEvents() == 1 && inStep.Events() == 2, "one before its audio and one after all of it: one late, of two", Describe(ok));
			PieceAssembler measured;
			measured.AddAudio(chunk.data(), chunk.size());
			measured.AddEvent(WordEvent(0), 0.5f, false);
			measured.Release(0, bps, true);
			Check(measured.LateEvents() == 0, "a provider's measured time is never taken for late");
			// A finished piece holds nothing. (Its counters of events stay
			// readable for the caller; nothing of its audio does.)
			Check(late.HeldBytes() == 0 && late.Bytes() == 0 && inStep.HeldBytes() == 0 && inStep.Bytes() == 0,
				"a finished piece holds no audio: not a byte, and no underflow either");
		}
	}

	void TestQueue()
	{
		using SynthesisPipeline::Queue;
		using SynthesisPipeline::QueueItem;
		std::atomic_bool cancelled{ false };

		Queue q;
		QueueItem out;
		Check(q.WaitAndPop(out, 0) == Queue::Pop::Timeout, "an open queue with nothing in it times out");
		QueueItem full; full.audio.assign(150, 0);
		Check(q.Push(std::move(full), 150, cancelled), "the first item goes in");
		Check(q.WaitForAudio(150, 0) == Queue::Wait::Ready && q.WaitForAudio(151, 0) == Queue::Wait::Timeout, "the queue knows how much audio it holds");

		QueueItem next; next.audio.assign(100, 0);
		std::thread waits([&] { Check(q.Push(std::move(next), 150, cancelled), "a push waits for room, then goes in"); });
		std::this_thread::sleep_for(std::chrono::milliseconds(80));
		Check(q.WaitAndPop(out, 0) == Queue::Pop::Item && out.audio.size() == 150, "taking the item makes room");
		waits.join();
		Check(q.WaitAndPop(out, 0) == Queue::Pop::Item && out.audio.size() == 100, "the push that waited went in");

		QueueItem fill; fill.audio.assign(150, 0);
		q.Push(std::move(fill), 150, cancelled);
		QueueItem refusedItem; refusedItem.audio.assign(100, 0);
		std::thread refused([&] { Check(!q.Push(std::move(refusedItem), 150, cancelled), "a push that was cancelled is refused"); });
		std::this_thread::sleep_for(std::chrono::milliseconds(80));
		cancelled = true;
		q.Wake();
		refused.join();

		Queue r;
		std::atomic_bool notCancelled{ false };
		QueueItem c; c.audio.assign(100, 0);
		QueueItem d; d.audio.assign(100, 0);
		r.Push(std::move(c), 150, notCancelled);
		r.Push(std::move(d), 150, notCancelled);
		r.Close();
		// Closed with its last item still waiting: nothing more can come, so
		// waiting for more audio ends — an utterance shorter than the cushion.
		Check(r.WaitForAudio(100000, 10) == Queue::Wait::Closed, "waiting for audio ends once the worker is done, its last item still queued");
		Check(r.WaitAndPop(out, 1000) == Queue::Pop::Item && out.audio.size() == 100, "what was queued still comes out after closing");
		Check(r.WaitAndPop(out, 1000) == Queue::Pop::Item && out.audio.size() == 100, "and the rest of it");
		Check(r.WaitAndPop(out, 1000) == Queue::Pop::Closed, "then the queue says it is closed");
		Check(r.WaitForAudio(1, 10) == Queue::Wait::Closed, "and so does waiting for audio");
		r.Clear();
		Check(r.WaitAndPop(out, 0) == Queue::Pop::Timeout, "a cleared queue is open and empty again");
	}
}

int main()
{
	TestSentenceEnds();
	TestPieces();
	TestAssembler();
	TestQueue();
	std::printf("%s: %d failure(s)\n", g_failures == 0 ? "PASS" : "FAIL", g_failures);
	return g_failures;
}
#include "NakApi.h"

#include <array>
#include <fstream>
#include <iostream>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>
#ifdef _WIN32
#include <windows.h>
#else
#include <dlfcn.h>
#endif

#define CHECK(expr) do { if (!(expr)) throw std::runtime_error(#expr); } while (false)

struct Game { std::string Name, First, Alt; };

static std::string Profile(const Game& game, const std::string& id)
{
    return R"({"Game":")" + game.Name + R"(","Id":")" + id +
        R"(","Personality":"신중함","Need":"hunger","InitialNeed":40,"RisePerTick":5,)"
        R"("Memories":[{"Partner":"helper","TrustDelta":5}],"Actions":[{"Id":")" + game.First +
        R"(","Target":"shared","Partner":"민호","Priority":5,"Affinity":20,"Relief":60,"NeedsConsent":true},)"
        R"({"Id":")" + game.Alt + R"(","Priority":15}]})";
}

int main(int argc, char** argv)
{
    CHECK(argc == 3);
#ifdef _WIN32
    auto lib = LoadLibraryA(argv[1]);
    auto symbol = [&](const char* name) { return GetProcAddress(lib, name); };
#else
    auto lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!lib) std::cerr << dlerror() << '\n';
    auto symbol = [&](const char* name) { return dlsym(lib, name); };
#endif
    CHECK(lib);
    const auto abi = reinterpret_cast<NakAbi>(symbol("nak_abi"));
    const auto open = reinterpret_cast<NakOpen>(symbol("nak_open"));
    const auto apply = reinterpret_cast<NakApply>(symbol("nak_apply"));
    const auto save = reinterpret_cast<NakSave>(symbol("nak_save"));
    const auto close = reinterpret_cast<NakClose>(symbol("nak_close"));
    CHECK(abi && abi() == 1 && open && apply && save && close);
    NakState s{};
    CHECK(!s.SupportsGoals());
    using Cmd = NakCommand;
    CHECK(!s.SupportsCharacterSettings());
    const auto guide = open(R"({"Id":"guide","DisplayName":"안내인","EnableActions":false,"RecordInteractions":false})", "", 0, &s);
    CHECK(guide && s.SupportsCharacterSettings() && s.Index == -1);
    CHECK(apply(guide, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && !s.Ticket);
    CHECK(apply(guide, Cmd::Observe, 1, 10, 0, "guest", &s) == 0 && !s.LastEvent);
    CHECK(close(guide) == 1);
    const auto gardener = open(R"({"Id":"gardener","Voice":"존댓말","Influences":[{"Kind":"joy","IsEmotion":true,"Points":50}],)"
        R"("Actions":[{"Id":"water","Priority":30},{"Id":"help","Priority":15,"Partner":"guest"}]})", "", 0, &s);
    const auto gift = R"({"Partner":"guest","Kind":"seed","Emotion":"joy","DecayPerTick":1,"MemoryKey":"gift"})";
    CHECK(gardener && apply(gardener, Cmd::Interaction, 1, 0, 90, gift, &s) == 1 && s.LastEvent == 1);
    CHECK(apply(gardener, Cmd::Interaction, 1, 50, 90, gift, &s) == 0);
    CHECK(apply(gardener, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && s.Index == 1 && s.Ticket);
    CHECK(close(gardener) == 1);
    std::cout << "NATIVE_CHARACTER_PASS dialogue_only=true emotion=true duplicate=0\n";
    const auto limited = open(R"({"MaxSteps":1,"Actions":[{"Id":"prep","Goal":"served","Provides":["cup"]},{"Id":"deliver","Goal":"served","Requires":["cup"],"Provides":["served"]}]})", "", 0, &s);
    CHECK(limited && s.SupportsGoals() && s.SupportsPlanLimits());
    CHECK(apply(limited, Cmd::Step, 0, 0, 0, nullptr, &s) == 1 && !s.Ticket && s.PlanBlock() == 2);
    CHECK(apply(limited, Cmd::Fact, 0, 1, 0, "cup", &s) == 1);
    CHECK(apply(limited, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && s.Ticket && s.PlanBlock() == 0);
    CHECK(close(limited) == 1);
    CHECK(!open(nullptr, nullptr, 0, &s) && !open("{bad", nullptr, 0, &s));
    std::ifstream profiles(argv[2]);
    std::string row;
    int changes = 0;
    while (std::getline(profiles, row))
    {
        std::istringstream columns(row);
        std::string event, index, first, next, json;
        CHECK(std::getline(columns, event, '\t') && std::getline(columns, index, '\t') &&
              std::getline(columns, first, '\t') && std::getline(columns, next, '\t') && std::getline(columns, json));
        const int initial = std::stoi(index);
        const auto actor = open(json.c_str(), nullptr, 0, &s);
        CHECK(actor && apply(actor, Cmd::Step, 0, 0, 0, nullptr, &s) == 1 && s.Index == initial);
        const auto token = s.Ticket;
        if (event == "withdraw")
        {
            CHECK(apply(actor, Cmd::Available, 0, 0, 0, first.c_str(), &s) == 1);
            CHECK(apply(actor, Cmd::Finish, token, 1, 0, nullptr, &s) == 0);
        }
        else if (event == "decline") CHECK(apply(actor, Cmd::Consent, token, 0, 0, nullptr, &s) == 1);
        else if (event == "failure") CHECK(apply(actor, Cmd::Finish, token, 0, -80, nullptr, &s) == 1);
        else if (event == "cooldown") CHECK(apply(actor, Cmd::Finish, token, 1, 0, nullptr, &s) == 1);
        else
        {
            CHECK(apply(actor, Cmd::Cancel, token, 0, 0, nullptr, &s) == 1);
            if (event == "trust") CHECK(apply(actor, Cmd::Observe, 1, -30, 0, "player", &s) == 1);
            else if (event == "cue") CHECK(apply(actor, Cmd::Priority, 0, 50, 0, next.c_str(), &s) == 1);
            else
            {
                CHECK(event == "need" && apply(actor, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && s.Index == initial);
                CHECK(apply(actor, Cmd::Cancel, s.Ticket, 0, 0, nullptr, &s) == 1);
            }
        }
        CHECK(apply(actor, Cmd::Step, 2, 0, 0, nullptr, &s) == 1 && s.Index == 1 - initial);
        CHECK(apply(actor, Cmd::Finish, s.Ticket, 1, 0, nullptr, &s) == 1 && close(actor) == 1);
        ++changes;
        std::cout << "TRANSITION_PASS " << first << " -> " << next << " cause=" << event << '\n';
    }
    CHECK(changes == 7);
    const std::array<Game, 7> games{{
        {"Cafe","brew","wash"}, {"Life","deliver","note"}, {"Rhythm","duet","count"},
        {"Rpg","heal","fetch"}, {"Sports","pass","screen"}, {"Strategy","ferry","cart"},
        {"Survival","filter","boil"}
    }};
    for (const auto& game : games)
    {
        const auto planned = std::string(R"({"Game":")") + game.Name + R"(","FocusSearch":true,"Actions":[{"Id":")" +
            game.First + R"(","Goal":"done","Consumes":["ready"],"Provides":["done"],"NeedsConsent":true},{"Id":")" +
            game.Alt + R"(","Goal":"done","Provides":["ready"]}]})";
        const auto planner = open(planned.c_str(), "", 0, &s);
        CHECK(planner && s.SupportsGoals() && apply(planner, Cmd::Step, 0, 0, 0, nullptr, &s) == 1 && s.Index == 1);
        CHECK(apply(planner, Cmd::Finish, s.Ticket, 1, 0, nullptr, &s) == 1);
        CHECK(apply(planner, Cmd::Fact, 0, 2, 0, "ready", &s) == 0);
        CHECK(apply(planner, Cmd::Fact, 0, 1, 0, "ready", &s) == 1);
        CHECK(apply(planner, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && s.Index == 0 && s.Phase == 1);
        auto pending = s.Ticket;
        const int length = save(planner, nullptr, 0);
        CHECK(length > 1);
        std::vector<char> buffer(length);
        CHECK(save(planner, buffer.data(), length) == length && close(planner) == 1);
        const auto loaded = open(planned.c_str(), buffer.data(), 0, &s);
        CHECK(loaded && s.Ticket != pending && s.Phase == 1);
        CHECK(apply(loaded, Cmd::Fact, 0, 0, 0, "ready", &s) == 1 && s.Ticket == 0);
        CHECK(apply(loaded, Cmd::Step, 2, 0, 0, nullptr, &s) == 1 && s.Index == 1);
        CHECK(close(loaded) == 1);
        std::cout << "NATIVE_GOAL_PASS " << game.Name << '\n';
        auto profile = Profile(game, "누리");
        auto other = Profile(game, "다미");
        CHECK(!open(profile.c_str(), "null", 1, &s));
        const auto a = open(profile.c_str(), "", 1, &s);
        CHECK(a && s.Phase == 0 && s.Need == 40 && s.LastEvent == 1 && s.Index == -1);
        CHECK(apply(a, Cmd::Step, 0, 0, 0, nullptr, &s) == 1 && s.Index == 0 && s.Phase == 1);
        auto request = s.Ticket;
        CHECK(request != 0 && apply(a, Cmd::Finish, request, 1, 0, nullptr, &s) == 0);
        CHECK(apply(a, Cmd::Consent, request, 2, 0, nullptr, &s) == 0 && s.Ticket == request);
        const auto b = open(other.c_str(), nullptr, 1, &s);
        CHECK(b && apply(b, Cmd::Step, 0, 0, 0, nullptr, &s) == 1 && s.Index == 1);
        CHECK(apply(b, Cmd::Finish, s.Ticket, 1, 0, nullptr, &s) == 1);
        CHECK(apply(a, Cmd::Consent, request, 0, 0, nullptr, &s) == 1 && s.Phase == 0);
        CHECK(apply(a, Cmd::Step, 1, 0, 0, nullptr, &s) == 1 && s.Index == 1);
        CHECK(apply(a, Cmd::Cancel, s.Ticket, 0, 0, nullptr, &s) == 1);
        CHECK(apply(a, Cmd::AllowRetry, 0, 0, 0, game.First.c_str(), &s) == 1);
        CHECK(apply(a, Cmd::Step, 2, 0, 0, nullptr, &s) == 1 && s.Need == 50 && s.Index == 0);
        CHECK(apply(a, Cmd::Consent, request, 1, 0, nullptr, &s) == 0);
        auto fresh = s.Ticket;
        CHECK(apply(a, Cmd::Consent, fresh, 1, 0, nullptr, &s) == 1 && s.Phase == 2);
        auto started = s.Ticket;
        CHECK(fresh != started);
        const int size = save(a, nullptr, 0);
        CHECK(size > 1);
        std::vector<char> bytes(size, '#');
        CHECK(save(a, bytes.data(), size - 1) == size && bytes.front() == '#');
        CHECK(save(a, bytes.data(), size) == size && bytes.back() == 0);
        CHECK(open(profile.c_str(), bytes.data(), 1, &s) == 0);
        CHECK(close(a) == 1 && close(a) == 0 && save(a, nullptr, 0) < 0);
        CHECK(apply(a, Cmd::Read, 0, 0, 0, nullptr, &s) < 0);
        CHECK(!open(other.c_str(), bytes.data(), 1, &s));
        auto restored = open(profile.c_str(), bytes.data(), 1, &s);
        CHECK(restored && s.Ticket != started && s.Phase == 2 && s.Tick == 2 && s.LastEvent == 1);
        auto resumed = s.Ticket;
        CHECK(apply(restored, Cmd::Finish, started, 1, 80, nullptr, &s) == 0);
        CHECK(apply(restored, Cmd::Finish, resumed, 1, 80, nullptr, &s) == 1 && s.Need == 0);
        CHECK(apply(restored, Cmd::Finish, resumed, 1, 80, nullptr, &s) == 0);
        CHECK(apply(b, Cmd::Step, 3, 0, 0, nullptr, &s) == 1 && s.Index == 0);
        CHECK(apply(b, Cmd::Available, 0, 0, 0, game.First.c_str(), &s) == 1 && s.Ticket == 0);
        CHECK(apply(b, Cmd::Priority, 0, 10, 0, game.Alt.c_str(), &s) == 1);
        CHECK(apply(b, Cmd::Observe, 2, -50, 0, "민호", &s) == 1);
        CHECK(apply(b, Cmd::Observe, 2, 10, 0, "민호", &s) == 0);
        CHECK(close(b) == 1 && close(restored) == 1);
        std::cout << "NATIVE_GAME_PASS " << game.Name << '\n';
    }
    std::cout << "NATIVE_COMPONENT_PASS abi=1 games=7 utf8=true stale=0\n";
    // Native AOT libraries remain loaded until process exit.
}

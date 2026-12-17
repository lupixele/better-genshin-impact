#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Better Genshin Impact Build Trigger Script Python script to trigger CNB build"""

import requests
import json
import sys
import argparse

def trigger_build(token, branch="main", event="api_trigger_one", runid=None):
    """Trigger build request          Args:         token (str): authorization token         branch (str): branch name, default is main         event (str): event type, default is api_trigger_one         runid (str): run ID, optional parameter          Returns:         dict: API response result"""
    url = "https://api.cnb.cool/bettergi/better-genshin-impact/-/build/start"
    
    headers = {
        "Accept": "application/json",
        "Authorization": f"Bearer {token}",
        "Content-Type": "application/json",
        "Host": "api.cnb.cool",
        "Connection": "keep-alive"
    }
    
    data = {
        "branch": branch,
        "event": event
    }
    
    # If runid is provided, added to env
    if runid:
        data["env"] = {
            "RUN_ID": runid
        }
    
    try:
        print(f"Initiating build request...")
        print(f"URL: {url}")
        
        print(f"Request body:{json.dumps(data, indent=2, ensure_ascii=False)}")
        
        response = requests.post(url, headers=headers, json=data)
        
        print(f"Response status code:{response.status_code}")
        
        if response.status_code == 200:
            result = response.json()
            print("Build trigger successful!")
            print(f"Response content:{json.dumps(result, indent=2, ensure_ascii=False)}")
            return result
        else:
            print(f"Request failed:{response.status_code}")
            print(f"error message:{response.text}")
            return None
            
    except requests.exceptions.RequestException as e:
        print(f"Request exception:{e}")
        return None
    except json.JSONDecodeError as e:
        print(f"JSON parsing error:{e}")
        print(f"Response content:{response.text}")
        return None

def main():
    parser = argparse.ArgumentParser(description="Trigger Better Genshin Impact build")
    parser.add_argument("token", help="Authorization token")
    parser.add_argument("--branch", default="main", help="Branch name (default: main)")
    parser.add_argument("--event", default="api_trigger_one", help="Event type (default: api_trigger_one)")
    parser.add_argument("--runid", help="Run ID (optional)")
    
    args = parser.parse_args()
    
    if not args.token:
        print("Error: token parameter must be provided")
        sys.exit(1)
    
    result = trigger_build(args.token, args.branch, args.event, args.runid)
    
    if result is None:
        sys.exit(1)

if __name__ == "__main__":
    main()